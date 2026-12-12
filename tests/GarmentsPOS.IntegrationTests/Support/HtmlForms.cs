using System.Net;
using System.Text.RegularExpressions;

namespace GarmentsPOS.IntegrationTests.Support;

/// <summary>Minimal helpers for driving Razor forms in tests (antiforgery token, posting fields).</summary>
internal static partial class HtmlForms
{
    [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
    private static partial Regex TokenPattern();

    public static string AntiforgeryToken(string html)
    {
        var match = TokenPattern().Match(html);
        Assert.True(match.Success, "The page has no antiforgery token.");
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    /// <summary>GETs <paramref name="formPage"/>, then POSTs the fields plus its antiforgery token to <paramref name="action"/>.</summary>
    public static async Task<HttpResponseMessage> SubmitAsync(
        this HttpClient client, string formPage, string action, IDictionary<string, string> fields)
    {
        var ct = TestContext.Current.CancellationToken;
        var page = await client.GetStringAsync(new Uri(formPage, UriKind.Relative), ct);
        var values = new Dictionary<string, string>(fields) { ["__RequestVerificationToken"] = AntiforgeryToken(page) };
        using var content = new FormUrlEncodedContent(values);
        return await client.PostAsync(new Uri(action, UriKind.Relative), content, ct);
    }

    /// <summary>Like the dictionary overload, for forms that repeat a field name (checkbox lists).</summary>
    public static async Task<HttpResponseMessage> SubmitAsync(
        this HttpClient client, string formPage, string action, IEnumerable<KeyValuePair<string, string>> fields)
    {
        var ct = TestContext.Current.CancellationToken;
        var page = await client.GetStringAsync(new Uri(formPage, UriKind.Relative), ct);
        var values = new List<KeyValuePair<string, string>>(fields) { new("__RequestVerificationToken", AntiforgeryToken(page)) };
        using var content = new FormUrlEncodedContent(values);
        return await client.PostAsync(new Uri(action, UriKind.Relative), content, ct);
    }

    public static Task<HttpResponseMessage> SignInAsync(this HttpClient client, string login, string password, string? returnUrl = null) =>
        client.SubmitAsync(
            returnUrl is null ? "/Account/Login" : $"/Account/Login?returnUrl={Uri.EscapeDataString(returnUrl)}",
            "/Account/Login",
            new Dictionary<string, string> { ["Login"] = login, ["Password"] = password, ["ReturnUrl"] = returnUrl ?? string.Empty });
}
