using System.Net;
using GarmentsPOS.Application.Security;
using GarmentsPOS.IntegrationTests.Support;
using GarmentsPOS.Web.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.IntegrationTests.Security;

/// <summary>
/// QA-01: every role × every MVC endpoint of the running app. For each pair the test works out from the area guard
/// (<see cref="AreaAuthorizationConvention.AreaRoles"/>) and the action's policies (<see cref="RolePermissionMap"/>,
/// <see cref="AnyPermissionPolicies"/>) whether the role should get in, then calls the endpoint as that role. A refused
/// role must be sent to Access denied (or get 403); an admitted role must not be. Route values are placeholders
/// (999999 / "x"), so admitted calls end in 404, a validation page or the antiforgery check — never in a change:
/// POSTs carry no antiforgery token.
/// </summary>
public sealed class AuthorizationMatrixTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    public static TheoryData<string> AllRoles => new(Roles.All);

    private sealed record EndpointCase(string Method, string Path, string Name, string? Area, IReadOnlyList<string?> Policies);

    private IReadOnlyList<EndpointCase> Endpoints()
    {
        var sources = factory.Services.GetRequiredService<EndpointDataSource>();
        var cases = new List<EndpointCase>();
        foreach (var endpoint in sources.Endpoints.OfType<RouteEndpoint>())
        {
            if (endpoint.Metadata.GetMetadata<ControllerActionDescriptor>() is not { } action
                || endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null
                || action.ControllerTypeInfo.Assembly != typeof(AreaAuthorizationConvention).Assembly)
            {
                continue;
            }

            var path = Path(endpoint.RoutePattern);
            if (path is null)
            {
                continue;
            }

            var methods = endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["GET"];
            var policies = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(a => a.Policy).ToList();
            action.RouteValues.TryGetValue("area", out var area);
            cases.AddRange(methods.Where(m => m is "GET" or "POST").Select(m => new EndpointCase(m, path, $"{action.ControllerName}.{action.ActionName}", area, policies)));
        }

        return cases.DistinctBy(c => (c.Method, c.Path)).OrderBy(c => c.Path, StringComparer.Ordinal).ThenBy(c => c.Method, StringComparer.Ordinal).ToList();
    }

    /// <summary>The route with placeholder values: 999999 for numeric constraints, "x" otherwise; null for catch-alls.</summary>
    private static string? Path(RoutePattern pattern)
    {
        var parts = new List<string>();
        foreach (var segment in pattern.PathSegments)
        {
            var text = "";
            foreach (var part in segment.Parts)
            {
                switch (part)
                {
                    case RoutePatternLiteralPart literal:
                        text += literal.Content;
                        break;
                    case RoutePatternSeparatorPart separator:
                        text += separator.Content;
                        break;
                    case RoutePatternParameterPart parameter when parameter.IsCatchAll:
                        return null;
                    case RoutePatternParameterPart parameter when pattern.RequiredValues.TryGetValue(parameter.Name, out var required) && required is not null:
                        text += required.ToString(); // conventional routes: the endpoint's own area/controller/action
                        break;
                    case RoutePatternParameterPart parameter when parameter.IsOptional:
                        break;
                    case RoutePatternParameterPart parameter:
                        var numeric = parameter.ParameterPolicies.Any(p => p.Content is "int" or "long");
                        text += parameter.Default?.ToString() ?? (numeric ? "999999" : "x");
                        break;
                }
            }

            parts.Add(text);
        }

        return "/" + string.Join('/', parts.Where(p => p.Length > 0));
    }

    private static bool Admits(string role, EndpointCase endpoint)
    {
        if (endpoint.Area is { } area && AreaAuthorizationConvention.AreaRoles.TryGetValue(area, out var roles) && !roles.Contains(role))
        {
            return false;
        }

        var permissions = RolePermissionMap.For(role).ToHashSet(StringComparer.Ordinal);
        return endpoint.Policies.All(policy => policy is null
            || (AnyPermissionPolicies.All.TryGetValue(policy, out var anyOf) ? anyOf.Any(permissions.Contains) : permissions.Contains(policy)));
    }

    private static bool IsRefused(HttpResponseMessage response) =>
        response.StatusCode == HttpStatusCode.Forbidden
        || (response.StatusCode == HttpStatusCode.Redirect && (response.Headers.Location?.ToString() ?? "").Contains("/Account/AccessDenied", StringComparison.OrdinalIgnoreCase));

    private static bool IsSignedOut(HttpResponseMessage response) =>
        response.StatusCode == HttpStatusCode.Unauthorized
        || (response.StatusCode == HttpStatusCode.Redirect && (response.Headers.Location?.ToString() ?? "").Contains("/Account/Login", StringComparison.OrdinalIgnoreCase));

    [Fact]
    public void The_matrix_covers_every_area_and_both_methods()
    {
        var endpoints = Endpoints();

        TestContext.Current.TestOutputHelper?.WriteLine($"{endpoints.Count} endpoints: {endpoints.Count(e => e.Method == "GET")} GET, {endpoints.Count(e => e.Method == "POST")} POST.");
        Assert.True(endpoints.Count > 150, $"Only {endpoints.Count} endpoints found.");
        var areas = endpoints.Select(e => e.Area ?? "(none)").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Assert.True(AreaAuthorizationConvention.AreaRoles.Keys.All(a => areas.Contains(a, StringComparer.OrdinalIgnoreCase)),
            "Areas without endpoints in the matrix: " + string.Join(", ", AreaAuthorizationConvention.AreaRoles.Keys.Where(a => !areas.Contains(a, StringComparer.OrdinalIgnoreCase))));
        Assert.Contains(endpoints, e => e.Method == "POST");
    }

    [Theory]
    [MemberData(nameof(AllRoles))]
    public async Task Each_role_reaches_exactly_the_endpoints_its_permissions_allow(string role)
    {
        var userName = $"mx{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, role);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Redirect, (await client.SignInAsync(userName, SqliteWebApplicationFactory.Password)).StatusCode);

        var failures = new List<string>();
        var admitted = 0;
        foreach (var endpoint in Endpoints())
        {
            using var request = new HttpRequestMessage(new HttpMethod(endpoint.Method), new Uri(endpoint.Path, UriKind.Relative));
            if (endpoint.Method == "POST")
            {
                request.Content = new FormUrlEncodedContent([]);
            }

            using var response = await client.SendAsync(request, _ct);
            var expected = Admits(role, endpoint);
            admitted += expected ? 1 : 0;
            if (IsSignedOut(response))
            {
                failures.Add($"{endpoint.Method} {endpoint.Path} ({endpoint.Name}): signed out ({(int)response.StatusCode})");
            }
            else if (expected == IsRefused(response))
            {
                failures.Add($"{endpoint.Method} {endpoint.Path} ({endpoint.Name}): expected {(expected ? "admitted" : "refused")}, got {(int)response.StatusCode} {response.Headers.Location}");
            }
        }

        Assert.True(failures.Count == 0, $"{role}: {failures.Count} mismatches\n" + string.Join('\n', failures));
        Assert.True(admitted > 0, $"{role} reaches no endpoint at all.");
    }
}
