using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Domain.People;

namespace GarmentsPOS.Application.Features.People;

public sealed record EmployeeQuery(string? Search = null, EmploymentStatus? Status = null, int? Page = null, int? PageSize = null);

public sealed record EmployeeRow(
    int Id,
    string Code,
    string FullName,
    string Designation,
    string? Phone,
    DateOnly JoiningDate,
    EmploymentStatus Status,
    StaffAccount? Login);

public sealed record EmployeeInput
{
    /// <summary>Leave empty on a new employee to get the next EMP-#### code. Fixed once created.</summary>
    public string? Code { get; init; }

    public string FullName { get; init; } = string.Empty;

    public string Designation { get; init; } = string.Empty;

    public string? Phone { get; init; }

    public string? Email { get; init; }

    public string? Address { get; init; }

    public DateOnly? JoiningDate { get; init; }

    public EmploymentStatus Status { get; init; } = EmploymentStatus.Active;

    public string? NationalId { get; init; }
}

/// <summary>
/// An employee as shown to staff. <see cref="NationalId"/> is the full number only for holders of
/// <c>employees.manage</c>; others see it masked to its last four digits. <see cref="Login"/>'s last sign-in is Dhaka local time.
/// </summary>
public sealed record EmployeeDetails(
    int Id,
    string Code,
    string FullName,
    string Designation,
    string? Phone,
    string? Email,
    string? Address,
    DateOnly JoiningDate,
    EmploymentStatus Status,
    string? NationalId,
    DateTime CreatedAtLocal,
    StaffAccount? Login);

public static class EmployeeLimits
{
    public const int CodeLength = 20;
    public const int NameLength = 150;
    public const int DesignationLength = 100;
    public const int AddressLength = 500;
    public const int NationalIdMinDigits = 10;
    public const int NationalIdMaxDigits = 17;
}

public static class EmploymentStatuses
{
    /// <summary>Statuses whose linked login may still sign in (see Infrastructure AccountStatus).</summary>
    public static bool CanSignIn(EmploymentStatus status) => status is EmploymentStatus.Active or EmploymentStatus.OnLeave;
}
