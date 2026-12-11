using System.Net;
using System.Text.Json;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;

namespace GarmentsPOS.IntegrationTests.Hardening;

public sealed class ErrorHandlingTests(FaultyAppFactory factory) : IClassFixture<FaultyAppFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private HttpClient NewClient() => factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    [Fact]
    public async Task Browsers_get_a_friendly_error_page_with_a_reference_and_no_internals()
    {
        using var client = NewClient();

        var response = await client.GetAsync(new Uri("/test-faults/boom", UriKind.Relative), _ct);
        var html = await response.Content.ReadAsStringAsync(_ct);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Contains("Something went wrong", html, StringComparison.Ordinal);
        Assert.DoesNotContain(FaultyEndpointsController.SecretMessage, html, StringComparison.Ordinal);
        var correlationId = Assert.Single(response.Headers.GetValues("X-Correlation-ID"));
        Assert.Contains(correlationId, html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Scripts_get_problem_json_with_the_correlation_id()
    {
        using var client = NewClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/test-faults/boom");
        request.Headers.Accept.ParseAdd("application/json");

        var response = await client.SendAsync(request, _ct);
        var body = await response.Content.ReadAsStringAsync(_ct);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain(FaultyEndpointsController.SecretMessage, body, StringComparison.Ordinal);
        using var json = JsonDocument.Parse(body);
        Assert.Equal(500, json.RootElement.GetProperty("status").GetInt32());
        Assert.Equal(
            Assert.Single(response.Headers.GetValues("X-Correlation-ID")),
            json.RootElement.GetProperty("correlationId").GetString());
    }

    [Fact]
    public async Task Concurrency_conflicts_return_409_with_guidance()
    {
        using var client = NewClient();

        var response = await client.GetAsync(new Uri("/test-faults/conflict", UriKind.Relative), _ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("changed by someone else", await response.Content.ReadAsStringAsync(_ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Signed_in_users_get_a_friendly_404_page()
    {
        await factory.CreateUserAsync("wanderer");
        using var client = NewClient();
        await client.SignInAsync("wanderer", SqliteWebApplicationFactory.Password);

        var response = await client.GetAsync(new Uri("/no/such/page", UriKind.Relative), _ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("We couldn&#x27;t find that page", await response.Content.ReadAsStringAsync(_ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Signed_in_scripts_get_a_problem_404()
    {
        await factory.CreateUserAsync("scripter");
        using var client = NewClient();
        await client.SignInAsync("scripter", SqliteWebApplicationFactory.Password);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/no/such/api");
        request.Headers.Accept.ParseAdd("application/json");

        var response = await client.SendAsync(request, _ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }
}
