using System.Globalization;
using System.Security.Claims;
using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Security;

namespace GarmentsPOS.Web.Services;

/// <summary>Reads the signed-in user from the current HTTP request. Anonymous outside a request (e.g. seeding).</summary>
internal sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public bool IsAuthenticated => User?.Identity?.IsAuthenticated == true;

    public string? UserId => IsAuthenticated ? User!.FindFirstValue(ClaimTypes.NameIdentifier) : null;

    public string? UserName => IsAuthenticated ? User!.Identity!.Name : null;

    public int? EmployeeId => IntClaim(AppClaimTypes.EmployeeId);

    public int? SupplierId => IntClaim(AppClaimTypes.SupplierId);

    public bool HasPermission(string permission) =>
        IsAuthenticated && User!.HasClaim(AppClaimTypes.Permission, permission);

    private ClaimsPrincipal? User => accessor.HttpContext?.User;

    private int? IntClaim(string type) =>
        IsAuthenticated && int.TryParse(User!.FindFirstValue(type), NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
}
