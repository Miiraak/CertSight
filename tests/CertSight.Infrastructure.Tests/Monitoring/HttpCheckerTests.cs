using System.Net;
using System.Net.Sockets;
using System.Text;
using CertSight.Core.Monitoring;
using CertSight.Infrastructure.Monitoring;
using Microsoft.Extensions.Options;

namespace CertSight.Infrastructure.Tests.Monitoring;

public sealed class HttpCheckerTests
{
    private const string SecureHeaders =
        "Strict-Transport-Security: max-age=31536000; includeSubDomains\r\nContent-Security-Policy: default-src 'self'; frame-ancestors 'none'\r\n"
        + "X-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\n";

    [Fact]
    public async Task FollowsRedirectsAndReadsHeadersContentAndTheHttpsRedirect()
    {
        await using var site = new FakeHttpServer(path => path switch
        {
            "/" => Response("301 Moved Permanently", "Location: /home\r\n"),
            "/home" => Response("200 OK", SecureHeaders, "<html>Bienvenue chez le Client</html>"),
            _ => Response("404 Not Found"),
        });
        await using var plain = new FakeHttpServer(_ => Response("301 Moved Permanently", "Location: https://www.client.example/\r\n"));

        var result = await CheckAsync(plain.Port, site.Port, new("/", "bienvenue chez"));

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(200, result.StatusCode);
        Assert.Equal($"http://127.0.0.1:{site.Port}/home", result.FinalUrl);
        var redirect = Assert.Single(result.Redirects);
        Assert.Equal((301, $"http://127.0.0.1:{site.Port}/home"), (redirect.StatusCode, redirect.Location));
        Assert.True(result.HttpsRedirect);
        Assert.True(result.KeywordFound);
        Assert.Equal("nosniff", result.Headers.ContentTypeOptions);
        Assert.Equal("max-age=31536000; includeSubDomains", result.Headers.StrictTransportSecurity);
        Assert.Null(result.Headers.FrameOptions);
    }

    [Fact]
    public async Task ReportsErrorStatusesAndAMissingPlainHttpPort()
    {
        await using var site = new FakeHttpServer(_ => Response("503 Service Unavailable"));

        var result = await CheckAsync(ClosedPort(), site.Port, new());

        Assert.False(result.Succeeded);
        Assert.Equal(503, result.StatusCode);
        Assert.Equal("Réponse HTTP 503.", result.Error);
        Assert.Null(result.HttpsRedirect);
    }

    [Fact]
    public async Task RefusesPrivateAddresses()
    {
        await using var site = new FakeHttpServer(_ => Response("200 OK"));

        var result = await CheckAsync(site.Port, site.Port, new(), new ServerNetworkPolicy(_ => Task.FromResult(false)));

        Assert.False(result.Succeeded);
        Assert.Contains("privée", result.Error, StringComparison.Ordinal);
        Assert.Empty(site.Paths);
    }

    [Fact]
    public async Task ValidatesEachRedirectDestination()
    {
        using var target = new TcpListener(IPAddress.Loopback, 0);
        target.Start();
        var allowPrivate = true;
        await using var site = new FakeHttpServer(_ =>
        {
            allowPrivate = false;
            return Response("302 Found", $"Location: http://127.0.0.1:{((IPEndPoint)target.LocalEndpoint).Port}/\r\n");
        });
        var result = await CheckAsync(ClosedPort(), site.Port, new(), new ServerNetworkPolicy(_ => Task.FromResult(allowPrivate)));

        Assert.False(result.Succeeded);
        Assert.Contains("privée", result.Error, StringComparison.Ordinal);
        Assert.Single(result.Redirects);
        Assert.False(target.Pending());
    }

    [Theory]
    [InlineData("loop", "Plus de 5 redirections")]
    [InlineData("ftp", "pas HTTP ou HTTPS")]
    public async Task BoundsRedirects(string kind, string error)
    {
        var hops = 0;
        await using var site = new FakeHttpServer(_ => kind == "ftp"
            ? Response("302 Found", "Location: ftp://files.example/\r\n")
            : Response("302 Found", $"Location: /{++hops}\r\n"));

        var result = await CheckAsync(ClosedPort(), site.Port, new());

        Assert.False(result.Succeeded);
        Assert.Contains(error, result.Error, StringComparison.Ordinal);
        Assert.True(site.Paths.Count <= HttpCheckSnapshot.MaxRedirects + 1);
    }

    [Fact]
    public async Task ReadsABoundedPageToFindTheKeyword()
    {
        var body = new string('a', HttpChecker.MaxBodyBytes) + "needle";
        await using var site = new FakeHttpServer(_ => Response("200 OK", "", body));

        var result = await CheckAsync(ClosedPort(), site.Port, new("/", "needle"));

        Assert.True(result.Succeeded);
        Assert.False(result.KeywordFound);
    }

    [Theory]
    [InlineData("relative")]
    [InlineData("/with space")]
    [InlineData("//other.example/")]
    [InlineData("/#fragment")]
    public async Task RejectsInvalidPathsWithoutConnecting(string path)
    {
        var result = await CheckAsync(ClosedPort(), ClosedPort(), new(path));

        Assert.Equal("Chemin HTTP invalide.", result.Error);
    }

    private static async Task<HttpCheckResult> CheckAsync(int httpPort, int port, HttpCheckOptions checkOptions, ServerNetworkPolicy? policy = null)
    {
        using var checker = new HttpChecker(
            new HttpClient(HttpChecker.CreateHandler(policy ?? new ServerNetworkPolicy(_ => Task.FromResult(true)))),
            Options.Create(new MonitoringOptions { CheckTimeout = TimeSpan.FromSeconds(5) }), httpPort, Uri.UriSchemeHttp);
        return await checker.CheckAsync("127.0.0.1", port, checkOptions, TestContext.Current.CancellationToken);
    }

    private static string Response(string status, string headers = "", string body = "") =>
        $"HTTP/1.1 {status}\r\n{headers}Content-Type: text/html; charset=utf-8\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\nConnection: close\r\n\r\n{body}";

    private static int ClosedPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    /// <summary>Answers each HTTP request on a loopback port with the raw response built from its path, then closes the connection.</summary>
    private sealed class FakeHttpServer : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _loop;

        public FakeHttpServer(Func<string, string> respond)
        {
            _listener.Start();
            _loop = Task.Run(async () =>
            {
                var connections = new List<Task>();
                try
                {
                    while (!_stop.IsCancellationRequested)
                    {
                        var connection = await _listener.AcceptTcpClientAsync(_stop.Token);
                        connections.Add(AnswerAsync(connection, respond));
                    }
                }
                finally
                {
                    await Task.WhenAll(connections).ContinueWith(_ => { }, TaskScheduler.Default);
                }
            });
        }

        public List<string> Paths { get; } = [];

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            _listener.Stop();
            try
            {
                await _loop;
            }
            catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
            {
            }

            _stop.Dispose();
        }

        private async Task AnswerAsync(TcpClient connection, Func<string, string> respond)
        {
            using (connection)
            {
                await using var stream = connection.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
                var requestLine = await reader.ReadLineAsync(_stop.Token) ?? "";
                while (!string.IsNullOrEmpty(await reader.ReadLineAsync(_stop.Token)))
                {
                }

                var path = requestLine.Split(' ') is { Length: > 1 } parts ? parts[1] : "/";
                lock (Paths)
                {
                    Paths.Add(path);
                }

                await stream.WriteAsync(Encoding.UTF8.GetBytes(respond(path)), _stop.Token);
            }
        }
    }
}
