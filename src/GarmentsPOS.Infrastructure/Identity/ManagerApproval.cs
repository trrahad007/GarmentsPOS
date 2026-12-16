using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;

namespace GarmentsPOS.Infrastructure.Identity;

/// <summary>
/// Verifies a manager's credentials for an override. Uses <see cref="SignInManager{TUser}.CheckPasswordSignInAsync"/>
/// with lockout on failure, so repeated wrong passwords lock the manager's account like a normal sign-in would; it does
/// not sign anyone in or change the current user.
/// </summary>
public sealed class ManagerApproval(UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn, AppDbContext db) : IManagerApproval
{
    public async Task<string?> VerifyAsync(string login, string password, string permission, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(login) || string.IsNullOrEmpty(password))
        {
            return null;
        }

        var user = await users.FindByNameAsync(login.Trim()).ConfigureAwait(false) ?? await users.FindByEmailAsync(login.Trim()).ConfigureAwait(false);
        if (user is null || !await AccountStatus.IsActiveAsync(db, user, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var check = await signIn.CheckPasswordSignInAsync(user, password, lockoutOnFailure: true).ConfigureAwait(false);
        if (!check.Succeeded)
        {
            return null;
        }

        var roles = await users.GetRolesAsync(user).ConfigureAwait(false);
        return RolePermissionMap.For(roles).Contains(permission) ? user.Id : null;
    }
}
