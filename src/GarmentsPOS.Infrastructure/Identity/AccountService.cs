using GarmentsPOS.Application.Security;
using GarmentsPOS.Application.Features.Notifications;
using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Features.Accounts;
using GarmentsPOS.Domain.Administration;
using GarmentsPOS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;

namespace GarmentsPOS.Infrastructure.Identity;

/// <summary>Identity-backed sign-in, sign-out and password change, with every outcome written to <see cref="UserActivityLog"/>.</summary>
public sealed class AccountService(
    UserManager<ApplicationUser> userManager,
    SignInManager<ApplicationUser> signInManager,
    AppDbContext db,
    IClock clock,
    ICurrentUser currentUser,
    IRequestContext request,
    NotificationService notifications) : IAccountService
{
    public async Task<SignInOutcome> SignInAsync(string login, string password, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(login);
        ArgumentNullException.ThrowIfNull(password);
        login = login.Trim();

        var user = login.Contains('@', StringComparison.Ordinal)
            ? await userManager.FindByEmailAsync(login).ConfigureAwait(false)
            : await userManager.FindByNameAsync(login).ConfigureAwait(false);

        if (user is null)
        {
            await LogAsync(UserActivity.LoginFailed, null, login, cancellationToken).ConfigureAwait(false);
            return SignInOutcome.InvalidCredentials;
        }

        if (!await AccountStatus.IsActiveAsync(db, user, cancellationToken).ConfigureAwait(false))
        {
            // Only reveal that the account is deactivated to someone who knows its password.
            var passwordOk = await userManager.CheckPasswordAsync(user, password).ConfigureAwait(false);
            await LogAsync(passwordOk ? UserActivity.LoginBlockedInactive : UserActivity.LoginFailed, user.Id, user.UserName, cancellationToken).ConfigureAwait(false);
            return passwordOk ? SignInOutcome.Deactivated : SignInOutcome.InvalidCredentials;
        }

        var wasLockedOut = await userManager.IsLockedOutAsync(user).ConfigureAwait(false);
        var result = await signInManager.PasswordSignInAsync(user, password, isPersistent: false, lockoutOnFailure: true).ConfigureAwait(false);

        if (result.Succeeded)
        {
            user.LastLoginAt = clock.UtcNow;
            await userManager.UpdateAsync(user).ConfigureAwait(false);
            await LogAsync(UserActivity.LoginSucceeded, user.Id, user.UserName, cancellationToken).ConfigureAwait(false);
            return user.MustChangePassword ? SignInOutcome.MustChangePassword : SignInOutcome.Succeeded;
        }

        if (result.IsLockedOut)
        {
            if (!wasLockedOut)
            {
                // Tell administrators once, when this attempt caused the lockout (saved with the activity log below).
                await notifications.QueueForRoleAsync(Roles.Admin, new NotificationMessage(
                    $"Account locked: {user.UserName}",
                    $"{user.FullName} entered a wrong password too many times. The account unlocks automatically after the lockout period.",
                    Severity: NotificationSeverity.Warning), cancellationToken).ConfigureAwait(false);
            }

            await LogAsync(UserActivity.LockedOut, user.Id, user.UserName, cancellationToken).ConfigureAwait(false);
            return SignInOutcome.LockedOut;
        }

        await LogAsync(UserActivity.LoginFailed, user.Id, user.UserName, cancellationToken).ConfigureAwait(false);
        return SignInOutcome.InvalidCredentials;
    }

    public async Task SignOutAsync(CancellationToken cancellationToken = default)
    {
        var userId = currentUser.UserId;
        var userName = currentUser.UserName;
        await signInManager.SignOutAsync().ConfigureAwait(false);
        if (userId is not null)
        {
            await LogAsync(UserActivity.Logout, userId, userName, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task<Result> ChangePasswordAsync(string currentPassword, string newPassword, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(currentPassword);
        ArgumentNullException.ThrowIfNull(newPassword);

        var user = currentUser.UserId is { } id ? await userManager.FindByIdAsync(id).ConfigureAwait(false) : null;
        if (user is null)
        {
            return Result.Fail("account.not_signed_in", "Sign in again to change your password.");
        }

        if (string.Equals(currentPassword, newPassword, StringComparison.Ordinal))
        {
            return Result.Fail("account.password_unchanged", "Choose a password that is different from your current one.");
        }

        var change = await userManager.ChangePasswordAsync(user, currentPassword, newPassword).ConfigureAwait(false);
        if (!change.Succeeded)
        {
            return Result.Fail(change.Errors.Select(e => new Error(
                $"account.{e.Code}",
                e.Code == nameof(IdentityErrorDescriber.PasswordMismatch) ? "Your current password is incorrect." : e.Description)));
        }

        if (user.MustChangePassword)
        {
            user.MustChangePassword = false;
            await userManager.UpdateAsync(user).ConfigureAwait(false);
        }

        await signInManager.RefreshSignInAsync(user).ConfigureAwait(false); // new security stamp + claims
        await LogAsync(UserActivity.PasswordChanged, user.Id, user.UserName, cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    private async Task LogAsync(UserActivity activity, string? userId, string? userName, CancellationToken cancellationToken)
    {
        db.UserActivityLogs.Add(new UserActivityLog
        {
            UserId = userId,
            UserName = userName is { Length: > 256 } ? userName[..256] : userName,
            Activity = activity,
            IpAddress = request.IpAddress,
            UserAgent = request.UserAgent,
            CreatedAt = clock.UtcNow,
        });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}
