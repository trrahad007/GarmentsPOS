using System.Globalization;
using System.Security.Claims;
using GarmentsPOS.Application.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace GarmentsPOS.Infrastructure.Identity;

/// <summary>
/// Builds the sign-in principal: Identity's user and role claims plus the user's permissions
/// (from <see cref="RolePermissionMap"/>), full name and employee/supplier link.
/// The principal is rebuilt at every security-stamp validation, so role changes apply within minutes.
/// </summary>
public sealed class ApplicationClaimsPrincipalFactory(
    UserManager<ApplicationUser> userManager,
    RoleManager<ApplicationRole> roleManager,
    IOptions<IdentityOptions> options)
    : UserClaimsPrincipalFactory<ApplicationUser, ApplicationRole>(userManager, roleManager, options)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(ApplicationUser user)
    {
        ArgumentNullException.ThrowIfNull(user);
        var identity = await base.GenerateClaimsAsync(user).ConfigureAwait(false);

        identity.AddClaim(new Claim(AppClaimTypes.FullName, user.FullName));
        if (user.EmployeeId is { } employeeId)
        {
            identity.AddClaim(new Claim(AppClaimTypes.EmployeeId, employeeId.ToString(CultureInfo.InvariantCulture)));
        }

        if (user.SupplierId is { } supplierId)
        {
            identity.AddClaim(new Claim(AppClaimTypes.SupplierId, supplierId.ToString(CultureInfo.InvariantCulture)));
        }

        if (user.MustChangePassword)
        {
            identity.AddClaim(new Claim(AppClaimTypes.MustChangePassword, "true"));
        }

        var roles = await UserManager.GetRolesAsync(user).ConfigureAwait(false);
        foreach (var permission in RolePermissionMap.For(roles).Order(StringComparer.Ordinal))
        {
            identity.AddClaim(new Claim(AppClaimTypes.Permission, permission));
        }

        return identity;
    }
}
