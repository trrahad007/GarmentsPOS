using GarmentsPOS.Application.Common.Results;

namespace GarmentsPOS.Application.Features.Accounts;

/// <summary>Sign-in, sign-out and self-service password change for the signed-in user.</summary>
public interface IAccountService
{
    /// <param name="login">Username or email address.</param>
    Task<SignInOutcome> SignInAsync(string login, string password, CancellationToken cancellationToken = default);

    Task SignOutAsync(CancellationToken cancellationToken = default);

    /// <summary>Changes the current user's password and clears any forced-change flag.</summary>
    Task<Result> ChangePasswordAsync(string currentPassword, string newPassword, CancellationToken cancellationToken = default);
}

public enum SignInOutcome
{
    Succeeded,

    /// <summary>Signed in, but the user must choose a new password before doing anything else.</summary>
    MustChangePassword,

    /// <summary>Unknown user or wrong password (deliberately not distinguished).</summary>
    InvalidCredentials,

    LockedOut,

    /// <summary>Correct password for a deactivated account. Never returned for a wrong password.</summary>
    Deactivated,
}
