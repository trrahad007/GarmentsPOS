using System.Globalization;
using System.Net.Mail;
using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Domain.People;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.People;

/// <summary>
/// Supplier records (PPL-01). Codes are fixed once created and never reused; names are unique among current
/// suppliers. Deactivating a supplier also locks out its portal logins (see Infrastructure AccountStatus).
/// Endpoint permissions (suppliers.view / suppliers.manage) are enforced by the controller.
/// </summary>
public sealed class SupplierService(IApplicationDbContext db, IPortalAccounts portalAccounts, IBusinessCalendar calendar)
{
    public const string CodePrefix = "SUP-";

    public async Task<PagedResult<SupplierRow>> ListAsync(SupplierQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var suppliers = db.Suppliers.AsNoTracking();
        var search = query.Search?.Trim();
        if (!string.IsNullOrEmpty(search))
        {
            suppliers = suppliers.Where(s => s.SupplierCode.Contains(search) || s.SupplierName.Contains(search)
                || (s.CompanyName != null && s.CompanyName.Contains(search)) || (s.ContactPerson != null && s.ContactPerson.Contains(search))
                || (s.Phone != null && s.Phone.Contains(search)) || (s.Email != null && s.Email.Contains(search)));
        }

        suppliers = query.Status switch
        {
            ActiveFilter.Active => suppliers.Where(s => s.IsActive),
            ActiveFilter.Inactive => suppliers.Where(s => !s.IsActive),
            _ => suppliers,
        };

        var page = await suppliers
            .OrderBy(s => s.SupplierName).ThenBy(s => s.SupplierCode)
            .Select(s => new SupplierRow(s.Id, s.SupplierCode, s.SupplierName, s.CompanyName, s.ContactPerson, s.Phone, s.Email, s.PaymentTermsDays, s.IsActive, 0))
            .ToPagedResultAsync(new PageRequest(query.Page, query.PageSize), cancellationToken)
            .ConfigureAwait(false);

        var counts = await portalAccounts.CountBySupplierAsync(page.Items.Select(s => s.Id).ToList(), cancellationToken).ConfigureAwait(false);
        return new PagedResult<SupplierRow>(
            page.Items.Select(s => s with { PortalAccounts = counts.GetValueOrDefault(s.Id) }).ToList(), page.Page, page.PageSize, page.TotalCount);
    }

    public async Task<SupplierDetails?> GetDetailsAsync(int id, CancellationToken cancellationToken = default)
    {
        var s = await db.Suppliers.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancellationToken).ConfigureAwait(false);
        if (s is null)
        {
            return null;
        }

        var accounts = await portalAccounts.ForSupplierAsync(id, cancellationToken).ConfigureAwait(false);
        return new SupplierDetails(s.Id, s.SupplierCode, s.SupplierName, s.CompanyName, s.ContactPerson, s.Phone, s.Email, s.Address,
            s.PaymentTermsDays, s.IsActive, calendar.ToLocalTime(s.CreatedAt), accounts);
    }

    public async Task<SupplierInput?> GetForEditAsync(int id, CancellationToken cancellationToken = default) =>
        await db.Suppliers.AsNoTracking().Where(s => s.Id == id)
            .Select(s => new SupplierInput
            {
                Code = s.SupplierCode, Name = s.SupplierName, CompanyName = s.CompanyName, ContactPerson = s.ContactPerson,
                Phone = s.Phone, Email = s.Email, Address = s.Address, PaymentTermsDays = s.PaymentTermsDays, IsActive = s.IsActive,
            })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);

    /// <summary>The code a new supplier would get: SUP- plus one more than the highest SUP-#### ever used.</summary>
    public async Task<string> NextCodeAsync(CancellationToken cancellationToken = default)
    {
        var codes = await db.Suppliers.IgnoreQueryFilters().AsNoTracking()
            .Where(s => s.SupplierCode.StartsWith(CodePrefix))
            .Select(s => s.SupplierCode)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var highest = codes
            .Select(c => int.TryParse(c.AsSpan(CodePrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0)
            .DefaultIfEmpty(0).Max();
        return CodePrefix + (highest + 1).ToString("D4", CultureInfo.InvariantCulture);
    }

    /// <summary>Creates (id null) or updates a supplier. Returns its id.</summary>
    public async Task<Result<int>> SaveAsync(int? id, SupplierInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        Supplier? supplier = null;
        if (id is { } existingId)
        {
            supplier = await db.Suppliers.SingleOrDefaultAsync(s => s.Id == existingId, cancellationToken).ConfigureAwait(false);
            if (supplier is null)
            {
                return Result<int>.Fail(NotFound);
            }
        }

        var name = Clean(input.Name) ?? string.Empty;
        var company = Clean(input.CompanyName);
        var contact = Clean(input.ContactPerson);
        var phone = CleanPhone(input.Phone);
        var email = Clean(input.Email)?.ToLowerInvariant();
        var address = Clean(input.Address);

        if (name.Length is 0 or > SupplierLimits.NameLength)
        {
            return Fail("supplier.name", name.Length == 0 ? "Enter the supplier's name." : $"Use {SupplierLimits.NameLength} characters or fewer for the name.");
        }

        if (company is { Length: > SupplierLimits.NameLength } || contact is { Length: > SupplierLimits.ContactLength })
        {
            return Fail("supplier.length", $"Use {SupplierLimits.NameLength} characters or fewer for the company and contact names.");
        }

        if (phone is not null && !IsValidPhone(phone))
        {
            return Fail("supplier.phone", "Enter a phone number of 6 to 20 digits, e.g. 01712-345678 or +880 1712 345678.");
        }

        if (email is not null && !IsValidEmail(email))
        {
            return Fail("supplier.email", "Enter a valid email address, e.g. orders@example.com.");
        }

        if (address is { Length: > SupplierLimits.AddressLength })
        {
            return Fail("supplier.address", $"Use {SupplierLimits.AddressLength} characters or fewer for the address.");
        }

        if (input.PaymentTermsDays is < 0 or > SupplierLimits.MaxPaymentTermsDays)
        {
            return Fail("supplier.terms", $"Payment terms must be between 0 (on delivery) and {SupplierLimits.MaxPaymentTermsDays} days.");
        }

        var lowerName = name.ToLowerInvariant();
        if (await db.Suppliers.AnyAsync(s => s.SupplierName.ToLower() == lowerName && s.Id != id, cancellationToken).ConfigureAwait(false))
        {
            return Fail("supplier.name_taken", $"There is already a supplier called “{name}”.");
        }

        if (supplier is null)
        {
            var code = Clean(input.Code)?.ToUpperInvariant() ?? await NextCodeAsync(cancellationToken).ConfigureAwait(false);
            if (!IsValidCode(code))
            {
                return Fail("supplier.code", "Use 2–20 capital letters, digits and hyphens for the code, e.g. SUP-0012.");
            }

            if (await db.Suppliers.IgnoreQueryFilters().AnyAsync(s => s.SupplierCode == code, cancellationToken).ConfigureAwait(false))
            {
                return Fail("supplier.code_taken", $"The code {code} is already used (codes are never reused).");
            }

            supplier = new Supplier { SupplierCode = code, SupplierName = name };
            db.Suppliers.Add(supplier);
        }

        supplier.SupplierName = name;
        supplier.CompanyName = company;
        supplier.ContactPerson = contact;
        supplier.Phone = phone;
        supplier.Email = email;
        supplier.Address = address;
        supplier.PaymentTermsDays = input.PaymentTermsDays;
        supplier.IsActive = input.IsActive;

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result<int>.Success(supplier.Id);
    }

    public async Task<Result> SetActiveAsync(int id, bool active, CancellationToken cancellationToken = default)
    {
        var supplier = await db.Suppliers.SingleOrDefaultAsync(s => s.Id == id, cancellationToken).ConfigureAwait(false);
        if (supplier is null)
        {
            return Result.Fail(NotFound);
        }

        supplier.IsActive = active;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    /// <summary>Removes a supplier (soft delete) that nothing refers to; otherwise it should be deactivated.</summary>
    public async Task<Result> DeleteAsync(int id, CancellationToken cancellationToken = default)
    {
        var supplier = await db.Suppliers.SingleOrDefaultAsync(s => s.Id == id, cancellationToken).ConfigureAwait(false);
        if (supplier is null)
        {
            return Result.Fail(NotFound);
        }

        var logins = (await portalAccounts.CountBySupplierAsync([id], cancellationToken).ConfigureAwait(false)).GetValueOrDefault(id);
        if (logins > 0)
        {
            return Result.Fail("supplier.has_logins",
                $"{supplier.SupplierName} has {logins} portal login{(logins == 1 ? "" : "s")}, so it can't be removed. Deactivate it instead: that also locks out its logins.");
        }

        var orders = await db.PurchaseOrders.CountAsync(p => p.SupplierId == id, cancellationToken).ConfigureAwait(false);
        if (orders > 0)
        {
            return Result.Fail("supplier.has_orders",
                $"{supplier.SupplierName} has {orders} purchase order{(orders == 1 ? "" : "s")}, so it can't be removed. Deactivate it instead; its history stays.");
        }

        // Receipts and payments always belong to a purchase order, so the check above covers them.
        db.Suppliers.Remove(supplier);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    public static bool IsValidCode(string? code) =>
        code is { Length: >= 2 and <= SupplierLimits.CodeLength }
        && code.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '-')
        && code[0] != '-' && code[^1] != '-';

    /// <summary>Digits with optional leading + and separators (space, hyphen, brackets); 6–15 digits.</summary>
    public static bool IsValidPhone(string phone)
    {
        ArgumentNullException.ThrowIfNull(phone);
        var digits = phone.Count(char.IsAsciiDigit);
        return phone.Length <= SupplierLimits.PhoneLength
            && digits is >= 6 and <= 15
            && phone.Select((c, i) => char.IsAsciiDigit(c) || c is ' ' or '-' or '(' or ')' || (c == '+' && i == 0)).All(ok => ok);
    }

    public static bool IsValidEmail(string email)
    {
        ArgumentNullException.ThrowIfNull(email);
        return email.Length <= SupplierLimits.EmailLength
            && MailAddress.TryCreate(email, out var parsed)
            && string.Equals(parsed.Address, email, StringComparison.OrdinalIgnoreCase)
            && parsed.Host.Contains('.', StringComparison.Ordinal);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? CleanPhone(string? value) =>
        Clean(value) is { } phone ? string.Join(' ', phone.Split(' ', StringSplitOptions.RemoveEmptyEntries)) : null;

    private static Result<int> Fail(string code, string message) => Result<int>.Fail(code, message);

    private static readonly Error NotFound = new("supplier.not_found", "That supplier no longer exists. It may have been removed by someone else.");
}
