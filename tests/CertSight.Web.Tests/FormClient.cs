using System.Text.RegularExpressions;

namespace CertSight.Web.Tests;

/// <summary>Submits the static server-rendered forms of a page like a browser would.</summary>
internal static partial class FormClient
{
    /// <param name="tokenPath">Page to read the antiforgery token from, when <paramref name="path"/> does not render one.</param>
    public static async Task<HttpResponseMessage> SubmitAsync(
        HttpClient client, string path, string formName, IEnumerable<KeyValuePair<string, string>> fields, CancellationToken cancellationToken,
        string? tokenPath = null)
    {
        var token = await GetAntiforgeryTokenAsync(client, tokenPath ?? path, cancellationToken);
        using var content = new FormUrlEncodedContent(
        [
            .. fields,
            new("_handler", formName),
            new("__RequestVerificationToken", token),
        ]);
        return await client.PostAsync(path, content, cancellationToken);
    }

    /// <summary>Submits the logout form of the navigation menu.</summary>
    public static async Task<HttpResponseMessage> LogoutAsync(HttpClient client, CancellationToken cancellationToken)
    {
        var token = await GetAntiforgeryTokenAsync(client, "/", cancellationToken);
        using var content = new FormUrlEncodedContent([new("__RequestVerificationToken", token)]);
        return await client.PostAsync("/Account/Logout", content, cancellationToken);
    }

    public static Task<HttpResponseMessage> RegisterAsync(
        HttpClient client, string mspName, string email, string password, CancellationToken cancellationToken) =>
        SubmitAsync(client, "/Account/Register", "register",
        [
            new("Input.MspName", mspName),
            new("Input.Email", email),
            new("Input.Password", password),
            new("Input.ConfirmPassword", password),
        ], cancellationToken);

    public static Task<HttpResponseMessage> LoginAsync(
        HttpClient client, string email, string password, CancellationToken cancellationToken) =>
        SubmitAsync(client, "/Account/Login", "login",
        [
            new("Input.Email", email),
            new("Input.Password", password),
        ], cancellationToken);

    /// <summary>Path of the redirect target, whether the Location header is absolute or relative.</summary>
    public static string? RedirectPath(HttpResponseMessage response) =>
        response.Headers.Location is { } location ? new Uri(new Uri("https://localhost"), location).AbsolutePath : null;

    private static async Task<string> GetAntiforgeryTokenAsync(HttpClient client, string path, CancellationToken cancellationToken)
    {
        var page = await client.GetStringAsync(path, cancellationToken);
        var token = AntiforgeryTokenRegex().Match(page);
        Assert.True(token.Success, $"No antiforgery token on {path}.");
        return token.Groups[1].Value;
    }

    [GeneratedRegex("""name="__RequestVerificationToken"[^>]*value="([^"]+)"[^>]*>""")]
    private static partial Regex AntiforgeryTokenRegex();
}
