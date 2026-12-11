using System.Security.Claims;
using GarmentsPOS.Application.Common.Interfaces;

namespace GarmentsPOS.Web.Services;

/// <summary>Reads the signed-in user from the current HTTP request. Returns nulls outside a request (e.g. seeding).</summary>
internal sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public string? UserId => User?.FindFirstValue(ClaimTypes.NameIdentifier);

    public string? UserName => User?.Identity?.IsAuthenticated == true ? User.Identity.Name : null;

    private ClaimsPrincipal? User => accessor.HttpContext?.User;
}
