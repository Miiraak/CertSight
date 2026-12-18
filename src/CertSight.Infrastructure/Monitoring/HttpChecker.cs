using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using CertSight.Core.Monitoring;
using Microsoft.Extensions.Options;

namespace CertSight.Infrastructure.Monitoring;

/// <summary>
/// Website check: availability, redirects, security headers and optional expected content. Redirects are followed one by one
/// (at most <see cref="HttpCheckSnapshot.MaxRedirects"/>, HTTP and HTTPS only) and every connection goes through the anti-SSRF guard.
/// The certificate is validated: a site that browsers refuse is reported as failing. No script is run; the page is read only to
/// look for the expected text, up to <see cref="MaxBodyBytes"/>.
/// </summary>
public sealed class HttpChecker : IHttpChecker, IDisposable
{
    internal const int MaxBodyBytes = 256 * 1024;

    private const string UserAgent = "CertSight (+https://github.com/Miiraak/CertSight)";

    private readonly HttpClient _client;
    private readonly IOptions<MonitoringOptions> _options;
    private readonly int _httpPort;
    private readonly string _scheme;

    public HttpChecker(ServerNetworkPolicy networkPolicy, IOptions<MonitoringOptions> options)
        : this(new HttpClient(CreateHandler(networkPolicy)), options, 80, Uri.UriSchemeHttps)
    {
    }

    /// <param name="httpPort">Port of the plain HTTP redirect test (80); tests use another port.</param>
    /// <param name="scheme">Scheme of the checked site (HTTPS); tests use plain HTTP.</param>
    internal HttpChecker(HttpClient client, IOptions<MonitoringOptions> options, int httpPort, string scheme)
    {
        _client = client;
        _client.Timeout = Timeout.InfiniteTimeSpan;
        _options = options;
        _httpPort = httpPort;
        _scheme = scheme;
    }

    public void Dispose() => _client.Dispose();

    public async Task<HttpCheckResult> CheckAsync(string hostname, int port, HttpCheckOptions checkOptions, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(hostname);
        ArgumentNullException.ThrowIfNull(checkOptions);
        if (!MonitoredDomain.IsValidHttpPath(checkOptions.Path)
            || !Uri.TryCreate($"{_scheme}://{hostname}:{port}{checkOptions.Path}", UriKind.Absolute, out var url))
        {
            return HttpCheckResult.Failure("Chemin HTTP invalide.");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_options.Value.CheckTimeout);

        // Port 80 may be filtered: the redirect test has its own shorter budget and never fails the check.
        var httpsRedirect = port == 443 || _scheme == Uri.UriSchemeHttp
            ? HttpsRedirectAsync(hostname, timeout.Token)
            : Task.FromResult<bool?>(null);
        var redirects = new List<HttpRedirect>();
        var started = Stopwatch.GetTimestamp();
        HttpResponseMessage? response = null;
        try
        {
            while (true)
            {
                response = await GetAsync(url, timeout.Token);
                if (!IsRedirect(response.StatusCode) || response.Headers.Location is not { } location)
                {
                    break;
                }

                var next = location.IsAbsoluteUri ? location : new Uri(url, location);
                redirects.Add(new HttpRedirect((int)response.StatusCode, next.ToString()));
                if (redirects.Count > HttpCheckSnapshot.MaxRedirects)
                {
                    return Failed($"Plus de {HttpCheckSnapshot.MaxRedirects} redirections.", response, redirects, started, await httpsRedirect);
                }

                if (next.Scheme != Uri.UriSchemeHttps && next.Scheme != Uri.UriSchemeHttp)
                {
                    return Failed("Redirection vers une adresse qui n'est pas HTTP ou HTTPS.", response, redirects, started, await httpsRedirect);
                }

                response.Dispose();
                response = null;
                url = next;
            }

            var elapsed = ElapsedMs(started);
            var status = (int)response.StatusCode;
            bool? keywordFound = checkOptions.ExpectedKeyword is { } keyword && status < 400
                ? (await ReadBodyAsync(response, timeout.Token)).Contains(keyword, StringComparison.OrdinalIgnoreCase)
                : null;
            var succeeded = status < 400;
            return new HttpCheckResult(succeeded, succeeded ? null : $"Réponse HTTP {status}.")
            {
                StatusCode = status,
                ResponseTimeMs = elapsed,
                FinalUrl = url.ToString(),
                Redirects = redirects,
                HttpsRedirect = await httpsRedirect,
                Headers = ReadHeaders(response),
                KeywordFound = keywordFound,
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException
            or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            var message = ex switch
            {
                OperationCanceledException => "Délai dépassé.",
                HttpRequestException { InnerException: InvalidOperationException guard } => guard.Message,
                HttpRequestException { InnerException: System.Security.Authentication.AuthenticationException } =>
                    "Connexion TLS refusée : certificat non valide (voir le contrôle SSL/TLS).",
                HttpRequestException { InnerException: { } inner } => $"{ex.Message} ({inner.Message})",
                _ => ex.Message,
            };
            return new HttpCheckResult(false, message) { Redirects = redirects };
        }
        finally
        {
            response?.Dispose();
            await timeout.CancelAsync();
            await httpsRedirect;
        }
    }

    internal static SocketsHttpHandler CreateHandler(ServerNetworkPolicy networkPolicy) => new()
    {
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.All,
        MaxResponseHeadersLength = 64,
        PooledConnectionLifetime = TimeSpan.Zero,
        UseProxy = false,
        ConnectCallback = DependencyInjection.GuardedConnect(networkPolicy),
    };

    private async Task<HttpResponseMessage> GetAsync(Uri url, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd(UserAgent);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/html"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("*/*", 0.8));
        return await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
    }

    private async Task<bool?> HttpsRedirectAsync(string hostname, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_options.Value.CheckTimeout / 3);
        try
        {
            using var response = await GetAsync(new Uri($"http://{hostname}:{_httpPort}/"), timeout.Token);
            return IsRedirect(response.StatusCode) && response.Headers.Location is { } location
                && location.IsAbsoluteUri && location.Scheme == Uri.UriSchemeHttps;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or OperationCanceledException)
        {
            return null;
        }
    }

    private static HttpCheckResult Failed(
        string error, HttpResponseMessage response, List<HttpRedirect> redirects, long started, bool? httpsRedirect) =>
        new(false, error)
        {
            StatusCode = (int)response.StatusCode,
            ResponseTimeMs = ElapsedMs(started),
            Redirects = redirects,
            HttpsRedirect = httpsRedirect,
        };

    private static bool IsRedirect(HttpStatusCode status) =>
        status is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;

    private static int ElapsedMs(long started) => (int)Math.Min(int.MaxValue, Stopwatch.GetElapsedTime(started).TotalMilliseconds);

    private static SecurityHeaders ReadHeaders(HttpResponseMessage response) => new(
        Header(response, "Strict-Transport-Security"),
        Header(response, "Content-Security-Policy"),
        Header(response, "X-Content-Type-Options"),
        Header(response, "Referrer-Policy"),
        Header(response, "X-Frame-Options"));

    private static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) || response.Content.Headers.TryGetValues(name, out values)
            ? string.Join(", ", values)
            : null;

    /// <summary>Reads at most <see cref="MaxBodyBytes"/> of the (decompressed) page.</summary>
    private static async Task<string> ReadBodyAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var buffer = new byte[MaxBodyBytes];
        var length = 0;
        int read;
        while (length < buffer.Length && (read = await stream.ReadAsync(buffer.AsMemory(length), cancellationToken)) > 0)
        {
            length += read;
        }

        var encoding = Encoding.UTF8;
        if (response.Content.Headers.ContentType?.CharSet is { Length: > 0 } charset)
        {
            try
            {
                encoding = Encoding.GetEncoding(charset.Trim('"'));
            }
            catch (ArgumentException)
            {
                // Unknown charset: UTF-8 is the usual encoding of web pages.
            }
        }

        return encoding.GetString(buffer, 0, length);
    }
}
