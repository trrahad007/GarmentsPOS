namespace GarmentsPOS.Application.Common.Interfaces;

/// <summary>
/// Checks a manager's credentials entered at the counter (e.g. to approve a discount above the cashier's limit).
/// The password is verified by Identity with lockout, never trusted from a client flag (docs/ROLE_PERMISSIONS.md).
/// </summary>
public interface IManagerApproval
{
    /// <summary>The approving user's id when the login and password are right, the account is usable and it holds <paramref name="permission"/>; otherwise null.</summary>
    Task<string?> VerifyAsync(string login, string password, string permission, CancellationToken cancellationToken = default);
}
