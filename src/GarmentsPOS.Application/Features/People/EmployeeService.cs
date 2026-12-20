using System.Globalization;
using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Common.Validation;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.People;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.People;

/// <summary>
/// Employee records (PPL-03). Codes are EMP-#### (highest ever + 1), fixed once created and never reused.
/// A resigned or terminated employee's login stops working at its next sign-in or security-stamp check
/// (Infrastructure AccountStatus). Employees with a login or any sales history can't be removed: change their
/// status instead. Endpoint permissions (employees.view / employees.manage) are enforced by the controller;
/// the national ID is shown in full only to employees.manage holders.
/// </summary>
public sealed class EmployeeService(IApplicationDbContext db, IStaffAccounts staffAccounts, ICurrentUser currentUser, IBusinessCalendar calendar)
{
    public const string CodePrefix = "EMP-";

    public async Task<PagedResult<EmployeeRow>> ListAsync(EmployeeQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var employees = db.Employees.AsNoTracking();
        var search = query.Search?.Trim();
        if (!string.IsNullOrEmpty(search))
        {
            employees = employees.Where(e => e.EmployeeCode.Contains(search) || e.FullName.Contains(search) || e.Designation.Contains(search)
                || (e.Phone != null && e.Phone.Contains(search)) || (e.Email != null && e.Email.Contains(search)));
        }

        if (query.Status is { } status)
        {
            employees = employees.Where(e => e.EmploymentStatus == status);
        }

        var page = await employees.OrderBy(e => e.FullName).ThenBy(e => e.EmployeeCode)
            .Select(e => new EmployeeRow(e.Id, e.EmployeeCode, e.FullName, e.Designation, e.Phone, e.JoiningDate, e.EmploymentStatus, null))
            .ToPagedResultAsync(new PageRequest(query.Page, query.PageSize), cancellationToken).ConfigureAwait(false);

        var logins = await staffAccounts.ForEmployeesAsync(page.Items.Select(e => e.Id).ToList(), cancellationToken).ConfigureAwait(false);
        return new PagedResult<EmployeeRow>(
            page.Items.Select(e => e with { Login = logins.GetValueOrDefault(e.Id) }).ToList(), page.Page, page.PageSize, page.TotalCount);
    }

    public async Task<EmployeeDetails?> GetDetailsAsync(int id, CancellationToken cancellationToken = default)
    {
        var e = await db.Employees.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancellationToken).ConfigureAwait(false);
        if (e is null)
        {
            return null;
        }

        var login = (await staffAccounts.ForEmployeesAsync([id], cancellationToken).ConfigureAwait(false)).GetValueOrDefault(id);
        if (login?.LastLoginAt is { } lastUtc)
        {
            login = login with { LastLoginAt = calendar.ToLocalTime(lastUtc) };
        }

        var nationalId = e.NationalId is null || currentUser.HasPermission(Permissions.Administration.EmployeesManage)
            ? e.NationalId
            : Mask(e.NationalId);
        return new EmployeeDetails(e.Id, e.EmployeeCode, e.FullName, e.Designation, e.Phone, e.Email, e.Address, e.JoiningDate, e.EmploymentStatus,
            nationalId, calendar.ToLocalTime(e.CreatedAt), login);
    }

    public async Task<EmployeeInput?> GetForEditAsync(int id, CancellationToken cancellationToken = default) =>
        await db.Employees.AsNoTracking().Where(e => e.Id == id)
            .Select(e => new EmployeeInput
            {
                Code = e.EmployeeCode, FullName = e.FullName, Designation = e.Designation, Phone = e.Phone, Email = e.Email,
                Address = e.Address, JoiningDate = e.JoiningDate, Status = e.EmploymentStatus, NationalId = e.NationalId,
            })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);

    /// <summary>The code a new employee would get: EMP- plus one more than the highest EMP-#### ever used.</summary>
    public async Task<string> NextCodeAsync(CancellationToken cancellationToken = default)
    {
        var codes = await db.Employees.IgnoreQueryFilters().AsNoTracking()
            .Where(e => e.EmployeeCode.StartsWith(CodePrefix))
            .Select(e => e.EmployeeCode)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var highest = codes
            .Select(c => int.TryParse(c.AsSpan(CodePrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0)
            .DefaultIfEmpty(0).Max();
        return CodePrefix + (highest + 1).ToString("D4", CultureInfo.InvariantCulture);
    }

    /// <summary>Creates (id null) or updates an employee. Returns its id.</summary>
    public async Task<Result<int>> SaveAsync(int? id, EmployeeInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        Employee? employee = null;
        if (id is { } existingId)
        {
            employee = await db.Employees.SingleOrDefaultAsync(e => e.Id == existingId, cancellationToken).ConfigureAwait(false);
            if (employee is null)
            {
                return Result<int>.Fail(NotFound);
            }
        }

        var name = Clean(input.FullName) ?? string.Empty;
        var designation = Clean(input.Designation) ?? string.Empty;
        var phone = ContactFormat.CleanPhone(input.Phone);
        var email = Clean(input.Email)?.ToLowerInvariant();
        var address = Clean(input.Address);
        var nationalId = Clean(input.NationalId)?.Replace(" ", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal);

        if (name.Length is 0 or > EmployeeLimits.NameLength)
        {
            return Fail("employee.name", name.Length == 0 ? "Enter the employee's full name." : $"Use {EmployeeLimits.NameLength} characters or fewer for the name.");
        }

        if (designation.Length is 0 or > EmployeeLimits.DesignationLength)
        {
            return Fail("employee.designation", designation.Length == 0 ? "Enter the employee's job title, e.g. Sales associate." : $"Use {EmployeeLimits.DesignationLength} characters or fewer for the job title.");
        }

        if (phone is not null && !ContactFormat.IsValidPhone(phone))
        {
            return Fail("employee.phone", "Enter a phone number of 6 to 20 digits, e.g. 01712-345678 or +880 1712 345678.");
        }

        if (email is not null && !ContactFormat.IsValidEmail(email))
        {
            return Fail("employee.email", "Enter a valid email address, e.g. name@example.com.");
        }

        if (address is { Length: > EmployeeLimits.AddressLength })
        {
            return Fail("employee.address", $"Use {EmployeeLimits.AddressLength} characters or fewer for the address.");
        }

        if (nationalId is not null && (nationalId.Length is < EmployeeLimits.NationalIdMinDigits or > EmployeeLimits.NationalIdMaxDigits || !nationalId.All(char.IsAsciiDigit)))
        {
            return Fail("employee.nid", $"Enter the national ID as {EmployeeLimits.NationalIdMinDigits} to {EmployeeLimits.NationalIdMaxDigits} digits.");
        }

        if (input.JoiningDate is not { } joined)
        {
            return Fail("employee.joined", "Enter the date the employee joined.");
        }

        if (joined > calendar.Today)
        {
            return Fail("employee.joined", "The joining date can't be in the future.");
        }

        if (!Enum.IsDefined(input.Status))
        {
            return Fail("employee.status", "Choose an employment status.");
        }

        if (employee is null)
        {
            var code = Clean(input.Code)?.ToUpperInvariant() ?? await NextCodeAsync(cancellationToken).ConfigureAwait(false);
            if (!SupplierService.IsValidCode(code))
            {
                return Fail("employee.code", "Use 2–20 capital letters, digits and hyphens for the code, e.g. EMP-0012.");
            }

            if (await db.Employees.IgnoreQueryFilters().AnyAsync(e => e.EmployeeCode == code, cancellationToken).ConfigureAwait(false))
            {
                return Fail("employee.code_taken", $"The code {code} is already used (codes are never reused).");
            }

            employee = new Employee { EmployeeCode = code, FullName = name, Designation = designation };
            db.Employees.Add(employee);
        }

        employee.FullName = name;
        employee.Designation = designation;
        employee.Phone = phone;
        employee.Email = email;
        employee.Address = address;
        employee.JoiningDate = joined;
        employee.EmploymentStatus = input.Status;
        employee.NationalId = nationalId;

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result<int>.Success(employee.Id);
    }

    /// <summary>Removes (soft delete) an employee with no login and no sales history; otherwise change their status instead.</summary>
    public async Task<Result> DeleteAsync(int id, CancellationToken cancellationToken = default)
    {
        var employee = await db.Employees.SingleOrDefaultAsync(e => e.Id == id, cancellationToken).ConfigureAwait(false);
        if (employee is null)
        {
            return Result.Fail(NotFound);
        }

        if ((await staffAccounts.ForEmployeesAsync([id], cancellationToken).ConfigureAwait(false)).ContainsKey(id))
        {
            return Result.Fail("employee.has_login",
                $"{employee.FullName} has a login, so the record can't be removed. Set their status to Resigned or Terminated instead: that also locks the login.");
        }

        var hasHistory = await db.Sales.AnyAsync(s => s.SalespersonId == id, cancellationToken).ConfigureAwait(false)
            || await db.CashRegisterSessions.AnyAsync(s => s.OpenedByEmployeeId == id, cancellationToken).ConfigureAwait(false)
            || await db.HeldSales.AnyAsync(h => h.EmployeeId == id, cancellationToken).ConfigureAwait(false);
        if (hasHistory)
        {
            return Result.Fail("employee.has_history",
                $"{employee.FullName} has sales or register history, so the record can't be removed. Change their status instead; the history stays.");
        }

        db.Employees.Remove(employee);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    private static string Mask(string nationalId) =>
        nationalId.Length <= 4 ? new string('•', nationalId.Length) : new string('•', nationalId.Length - 4) + nationalId[^4..];

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static Result<int> Fail(string code, string message) => Result<int>.Fail(code, message);

    private static readonly Error NotFound = new("employee.not_found", "That employee no longer exists. It may have been removed by someone else.");
}
