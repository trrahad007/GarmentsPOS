using System.Globalization;
using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Common.Validation;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.People;
using GarmentsPOS.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.People;

/// <summary>
/// Customer records (PPL-02). Codes (CUS-####) are fixed once created and never reused. A phone number belongs to one
/// current customer, compared by its digits (<see cref="ContactFormat.PhoneKey"/>), so the counter can find a customer
/// by phone however it was typed. The credit limit can only be changed by holders of <c>customers.creditlimit.edit</c>
/// (Admin, Manager), checked here; the endpoint permissions (customers.view / customers.manage) are the controller's.
/// </summary>
public sealed class CustomerService(IApplicationDbContext db, ICurrentUser currentUser, IBusinessCalendar calendar)
{
    public const string CodePrefix = "CUS-";

    public async Task<PagedResult<CustomerRow>> ListAsync(CustomerQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var customers = Matching(db.Customers.AsNoTracking(), query.Search);
        customers = query.Status switch
        {
            ActiveFilter.Active => customers.Where(c => c.IsActive),
            ActiveFilter.Inactive => customers.Where(c => !c.IsActive),
            _ => customers,
        };
        if (query.WithDue)
        {
            customers = customers.Where(c => db.Sales.Any(s => s.CustomerId == c.Id && s.Status == SaleStatus.Completed && s.DueAmount > 0m));
        }

        return await customers.OrderBy(c => c.FullName).ThenBy(c => c.CustomerCode)
            .Select(c => new CustomerRow(c.Id, c.CustomerCode, c.FullName, c.Phone, c.Email, c.CreditLimit, c.IsActive))
            .ToPagedResultAsync(new PageRequest(query.Page, query.PageSize), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Active customers matching a name, code or phone (any format), exact phone matches first. For the POS search.</summary>
    public async Task<IReadOnlyList<CustomerLookup>> LookupAsync(string? term, CancellationToken cancellationToken = default)
    {
        var search = term?.Trim();
        if (string.IsNullOrEmpty(search) || search.Length < 2)
        {
            return [];
        }

        var key = ContactFormat.PhoneKey(search);
        var matches = await Matching(db.Customers.AsNoTracking().Where(c => c.IsActive), search)
            .OrderBy(c => c.FullName).ThenBy(c => c.CustomerCode)
            .Take(CustomerLimits.LookupResults)
            .Select(c => new CustomerLookup(c.Id, c.CustomerCode, c.FullName, c.Phone, c.CreditLimit))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return key is null ? matches : matches.OrderByDescending(m => ContactFormat.PhoneKey(m.Phone) == key).ToList();
    }

    public async Task<CustomerDetails?> GetDetailsAsync(int id, CancellationToken cancellationToken = default)
    {
        var c = await db.Customers.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancellationToken).ConfigureAwait(false);
        return c is null
            ? null
            : new CustomerDetails(c.Id, c.CustomerCode, c.FullName, c.Phone, c.Email, c.Address, c.CreditLimit, c.IsActive, calendar.ToLocalTime(c.CreatedAt));
    }

    public async Task<CustomerInput?> GetForEditAsync(int id, CancellationToken cancellationToken = default) =>
        await db.Customers.AsNoTracking().Where(c => c.Id == id)
            .Select(c => new CustomerInput
            {
                Code = c.CustomerCode, Name = c.FullName, Phone = c.Phone, Email = c.Email, Address = c.Address,
                CreditLimit = c.CreditLimit, IsActive = c.IsActive,
            })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);

    /// <summary>The code a new customer would get: CUS- plus one more than the highest CUS-#### ever used.</summary>
    public async Task<string> NextCodeAsync(CancellationToken cancellationToken = default)
    {
        var codes = await db.Customers.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.CustomerCode.StartsWith(CodePrefix)).Select(c => c.CustomerCode)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var highest = codes
            .Select(c => int.TryParse(c.AsSpan(CodePrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0)
            .DefaultIfEmpty(0).Max();
        return CodePrefix + (highest + 1).ToString("D4", CultureInfo.InvariantCulture);
    }

    /// <summary>Creates (id null) or updates a customer. Returns its id.</summary>
    public async Task<Result<int>> SaveAsync(int? id, CustomerInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        Customer? customer = null;
        if (id is { } existingId)
        {
            customer = await db.Customers.SingleOrDefaultAsync(c => c.Id == existingId, cancellationToken).ConfigureAwait(false);
            if (customer is null)
            {
                return Result<int>.Fail(NotFound);
            }
        }

        var name = Clean(input.Name) ?? string.Empty;
        var phone = ContactFormat.CleanPhone(input.Phone);
        var email = Clean(input.Email)?.ToLowerInvariant();
        var address = Clean(input.Address);

        if (name.Length is 0 or > CustomerLimits.NameLength)
        {
            return Fail("customer.name", name.Length == 0 ? "Enter the customer's name." : $"Use {CustomerLimits.NameLength} characters or fewer for the name.");
        }

        if (phone is not null && !ContactFormat.IsValidPhone(phone))
        {
            return Fail("customer.phone", "Enter a phone number of 6 to 20 digits, e.g. 01712-345678 or +880 1712 345678.");
        }

        if (email is not null && !ContactFormat.IsValidEmail(email))
        {
            return Fail("customer.email", "Enter a valid email address, e.g. name@example.com.");
        }

        if (address is { Length: > CustomerLimits.AddressLength })
        {
            return Fail("customer.address", $"Use {CustomerLimits.AddressLength} characters or fewer for the address.");
        }

        // The credit limit: only those allowed may change it; everyone else keeps what is there (0 for a new customer).
        var currentLimit = customer?.CreditLimit ?? 0m;
        var limit = input.CreditLimit;
        if (limit != currentLimit && !currentUser.HasPermission(Permissions.Parties.CustomersCreditLimitEdit))
        {
            return Fail("customer.credit_limit", "Only a manager can change a customer's credit limit.");
        }

        if (limit < 0m || decimal.Round(limit, 2) != limit || limit > CustomerLimits.MaxCreditLimit)
        {
            return Fail("customer.credit_limit", $"Enter a credit limit from ৳0 to ৳{CustomerLimits.MaxCreditLimit:N0}, in taka and paisa.");
        }

        var phoneKey = ContactFormat.PhoneKey(phone);
        if (phoneKey is not null)
        {
            var owner = await db.Customers.AsNoTracking().Where(c => c.PhoneKey == phoneKey && c.Id != id)
                .Select(c => new { c.FullName, c.CustomerCode }).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
            if (owner is not null)
            {
                return Fail("customer.phone_taken", $"{phone} already belongs to {owner.FullName} ({owner.CustomerCode}).");
            }
        }

        if (customer is null)
        {
            var code = Clean(input.Code)?.ToUpperInvariant() ?? await NextCodeAsync(cancellationToken).ConfigureAwait(false);
            if (!SupplierService.IsValidCode(code))
            {
                return Fail("customer.code", "Use 2–20 capital letters, digits and hyphens for the code, e.g. CUS-0012.");
            }

            if (await db.Customers.IgnoreQueryFilters().AnyAsync(c => c.CustomerCode == code, cancellationToken).ConfigureAwait(false))
            {
                return Fail("customer.code_taken", $"The code {code} is already used (codes are never reused).");
            }

            customer = new Customer { CustomerCode = code, FullName = name };
            db.Customers.Add(customer);
        }

        customer.FullName = name;
        customer.Phone = phone;
        customer.PhoneKey = phoneKey;
        customer.Email = email;
        customer.Address = address;
        customer.CreditLimit = limit;
        customer.IsActive = input.IsActive;

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result<int>.Success(customer.Id);
    }

    public async Task<Result> SetActiveAsync(int id, bool active, CancellationToken cancellationToken = default)
    {
        var customer = await db.Customers.SingleOrDefaultAsync(c => c.Id == id, cancellationToken).ConfigureAwait(false);
        if (customer is null)
        {
            return Result.Fail(NotFound);
        }

        customer.IsActive = active;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    /// <summary>Removes a customer (soft delete) with no sales or payments; otherwise they must be deactivated.</summary>
    public async Task<Result> DeleteAsync(int id, CancellationToken cancellationToken = default)
    {
        var customer = await db.Customers.SingleOrDefaultAsync(c => c.Id == id, cancellationToken).ConfigureAwait(false);
        if (customer is null)
        {
            return Result.Fail(NotFound);
        }

        if (await db.Sales.AnyAsync(x => x.CustomerId == id, cancellationToken).ConfigureAwait(false)
            || await db.Payments.AnyAsync(x => x.CustomerId == id, cancellationToken).ConfigureAwait(false))
        {
            return Result.Fail("customer.has_history",
                $"{customer.FullName} has sales or payments, so they can't be removed. Deactivate them instead; their history stays.");
        }

        db.Customers.Remove(customer);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    /// <summary>Name, code, email or phone contains the term; a term that looks like a phone also matches by its digits.</summary>
    private static IQueryable<Customer> Matching(IQueryable<Customer> customers, string? term)
    {
        var search = term?.Trim();
        if (string.IsNullOrEmpty(search))
        {
            return customers;
        }

        var key = search.Count(char.IsAsciiDigit) >= 4 ? ContactFormat.PhoneKey(search) : null;
        return customers.Where(c => c.FullName.Contains(search) || c.CustomerCode.Contains(search)
            || (c.Email != null && c.Email.Contains(search))
            || (c.Phone != null && c.Phone.Contains(search))
            || (key != null && c.PhoneKey != null && c.PhoneKey.Contains(key)));
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static Result<int> Fail(string code, string message) => Result<int>.Fail(code, message);

    private static readonly Error NotFound = new("customer.not_found", "That customer no longer exists. They may have been removed by someone else.");
}
