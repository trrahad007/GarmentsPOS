using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Features.People;

namespace GarmentsPOS.Application.Features.Accounts;

public sealed record UserQuery(string? Search = null, string? Role = null, ActiveFilter Status = ActiveFilter.All, int? Page = null, int? PageSize = null);

/// <summary>A login as listed for administrators. <see cref="LinkedTo"/> names the employee or supplier; times are Dhaka local.</summary>
public sealed record UserRow(string Id, string UserName, string FullName, string? Email, string? Role, bool IsActive, bool LockedOut, string? LinkedTo, DateTime? LastLoginAtLocal);

public sealed record UserDetails(
    string Id,
    string UserName,
    string FullName,
    string? Email,
    string? Role,
    bool IsActive,
    bool MustChangePassword,
    bool LockedOut,
    int? EmployeeId,
    string? EmployeeName,
    int? SupplierId,
    string? SupplierName,
    DateTime? LastLoginAtLocal,
    DateTime CreatedAtLocal,
    string ConcurrencyStamp,
    bool IsCurrentUser);

public sealed record NewUserInput
{
    public string UserName { get; init; } = string.Empty;

    public string FullName { get; init; } = string.Empty;

    public string Email { get; init; } = string.Empty;

    public string Role { get; init; } = string.Empty;

    public int? EmployeeId { get; init; }

    public int? SupplierId { get; init; }

    /// <summary>The first password. The user must change it at first sign-in.</summary>
    public string TemporaryPassword { get; init; } = string.Empty;
}

public sealed record EditUserInput
{
    public string FullName { get; init; } = string.Empty;

    public string Email { get; init; } = string.Empty;

    public string Role { get; init; } = string.Empty;

    public int? EmployeeId { get; init; }

    public int? SupplierId { get; init; }

    /// <summary>The stamp shown on the form: a stale edit is refused.</summary>
    public string ConcurrencyStamp { get; init; } = string.Empty;
}

public sealed record LinkOption(int Id, string Name, string Code);

/// <summary>Employees without a login (plus the one already linked) and active suppliers, for the user form.</summary>
public sealed record UserFormOptions(IReadOnlyList<LinkOption> Employees, IReadOnlyList<LinkOption> Suppliers);

public static class UserLimits
{
    public const int UserNameMinLength = 3;
    public const int UserNameMaxLength = 50;
    public const int FullNameLength = 150;
    public const int EmailLength = 256;
}

/// <summary>
/// Login administration (PPL-04), implemented in Infrastructure over ASP.NET Core Identity. Every method checks
/// <c>users.view</c> / <c>users.manage</c> itself. Staff roles other than Admin need a current employee (one login per
/// employee); Supplier logins need an active supplier. Nobody changes their own role or deactivates themselves, and
/// the last active administrator can't be removed. Role changes, deactivation and password resets renew the user's
/// security stamp, so their open sessions end at the next check (5 minutes). Reset passwords are temporary.
/// </summary>
public interface IUserAdministration
{
    Task<PagedResult<UserRow>> ListAsync(UserQuery query, CancellationToken cancellationToken = default);

    Task<UserDetails?> GetAsync(string id, CancellationToken cancellationToken = default);

    Task<UserFormOptions> OptionsAsync(string? forUserId, CancellationToken cancellationToken = default);

    Task<Result<string>> CreateAsync(NewUserInput input, CancellationToken cancellationToken = default);

    Task<Result> UpdateAsync(string id, EditUserInput input, CancellationToken cancellationToken = default);

    Task<Result> SetActiveAsync(string id, bool active, string concurrencyStamp, CancellationToken cancellationToken = default);

    Task<Result> ResetPasswordAsync(string id, string temporaryPassword, string concurrencyStamp, CancellationToken cancellationToken = default);

    Task<Result> UnlockAsync(string id, CancellationToken cancellationToken = default);
}
