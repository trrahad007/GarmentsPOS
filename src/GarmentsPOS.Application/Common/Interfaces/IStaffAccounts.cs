namespace GarmentsPOS.Application.Common.Interfaces;

/// <summary>A staff login linked to an employee, as shown to staff (no credentials).</summary>
public sealed record StaffAccount(string UserName, string? Role, bool IsActive, DateTime? LastLoginAt);

/// <summary>Staff logins by employee (Identity lives in Infrastructure). Creating and changing logins is PPL-04.</summary>
public interface IStaffAccounts
{
    Task<IReadOnlyDictionary<int, StaffAccount>> ForEmployeesAsync(IReadOnlyCollection<int> employeeIds, CancellationToken cancellationToken = default);
}
