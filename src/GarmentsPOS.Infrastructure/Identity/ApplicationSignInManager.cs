using System.Security.Claims;
using GarmentsPOS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GarmentsPOS.Infrastructure.Identity;

/// <summary>
/// Adds the GarmentsPOS account rule to sign-in (<see cref="AccountStatus"/>): deactivated users, and portal users
/// of a deactivated or removed supplier, can neither sign in nor keep an existing session (the cookie is rejected at
/// the next security-stamp validation).
/// </summary>
public sealed class ApplicationSignInManager(
    UserManager<ApplicationUser> userManager,
    IHttpContextAccessor contextAccessor,
    IUserClaimsPrincipalFactory<ApplicationUser> claimsFactory,
    IOptions<IdentityOptions> optionsAccessor,
    ILogger<SignInManager<ApplicationUser>> logger,
    IAuthenticationSchemeProvider schemes,
    IUserConfirmation<ApplicationUser> confirmation,
    AppDbContext db)
    : SignInManager<ApplicationUser>(userManager, contextAccessor, claimsFactory, optionsAccessor, logger, schemes, confirmation)
{
    public override async Task<bool> CanSignInAsync(ApplicationUser user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return await AccountStatus.IsActiveAsync(db, user).ConfigureAwait(false) && await base.CanSignInAsync(user).ConfigureAwait(false);
    }

    public override async Task<ApplicationUser?> ValidateSecurityStampAsync(ClaimsPrincipal? principal)
    {
        var user = await base.ValidateSecurityStampAsync(principal).ConfigureAwait(false);
        return user is not null && await AccountStatus.IsActiveAsync(db, user).ConfigureAwait(false) ? user : null;
    }
}
