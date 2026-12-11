using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;

namespace GarmentsPOS.IntegrationTests.Hardening;

public sealed class SecurityHeaderTests(GarmentsWebApplicationFactory factory) : IClassFixture<GarmentsWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("/Account/Login")]
    [InlineData("/css/tokens.css")]
    [InlineData("/health")]
    public async Task Responses_carry_security_headers_and_an_enforced_CSP(string path)
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var response = await client.GetAsync(new Uri(path, UriKind.Relative), _ct);

        Assert.Equal("nosniff", Single(response, "X-Content-Type-Options"));
        Assert.Equal("DENY", Single(response, "X-Frame-Options"));
        Assert.Equal("strict-origin-when-cross-origin", Single(response, "Referrer-Policy"));
        Assert.Equal("same-origin", Single(response, "Cross-Origin-Opener-Policy"));
        var csp = Single(response, "Content-Security-Policy");
        Assert.Contains("default-src 'self'", csp, StringComparison.Ordinal);
        Assert.Contains("frame-ancestors 'none'", csp, StringComparison.Ordinal);
        Assert.DoesNotContain("unsafe-inline", csp, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_well_formed_incoming_correlation_id_is_kept()
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health");
        request.Headers.Add("X-Correlation-ID", "till-03-20261211-0042");

        var response = await client.SendAsync(request, _ct);

        Assert.Equal("till-03-20261211-0042", Single(response, "X-Correlation-ID"));
    }

    [Fact]
    public async Task A_malformed_incoming_correlation_id_is_replaced()
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health");
        request.Headers.TryAddWithoutValidation("X-Correlation-ID", "<script>alert(1)</script>");

        var response = await client.SendAsync(request, _ct);

        Assert.Matches("^[0-9a-f]{32}$", Single(response, "X-Correlation-ID"));
    }

    [Fact]
    public async Task Pages_contain_no_inline_styles_or_scripts_that_the_CSP_would_block()
    {
        using var client = factory.CreateClient();

        var html = await client.GetStringAsync(new Uri("/Account/Login", UriKind.Relative), _ct);

        Assert.DoesNotContain(" style=\"", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotMatch("<script(?![^>]*\\ssrc=)", html);
    }

    private static string Single(HttpResponseMessage response, string header) =>
        response.Headers.TryGetValues(header, out var values) ? Assert.Single(values)
        : response.Content.Headers.TryGetValues(header, out var contentValues) ? Assert.Single(contentValues)
        : throw new Xunit.Sdk.XunitException($"Missing header {header}.");
}
