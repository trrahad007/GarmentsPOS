namespace GarmentsPOS.Application.Features.People;

public sealed record CustomerQuery(string? Search = null, ActiveFilter Status = ActiveFilter.All, int? Page = null, int? PageSize = null, bool WithDue = false);

public sealed record CustomerRow(int Id, string Code, string Name, string? Phone, string? Email, decimal CreditLimit, bool IsActive);

/// <summary>A short match for the POS customer search (active customers only).</summary>
public sealed record CustomerLookup(int Id, string Code, string Name, string? Phone, decimal CreditLimit);

public sealed record CustomerInput
{
    /// <summary>Leave empty on a new customer to get the next CUS-#### code. Fixed once created.</summary>
    public string? Code { get; init; }

    public string Name { get; init; } = string.Empty;

    public string? Phone { get; init; }

    public string? Email { get; init; }

    public string? Address { get; init; }

    /// <summary>Changing it needs <c>customers.creditlimit.edit</c>; others keep the current limit (0 for new customers).</summary>
    public decimal CreditLimit { get; init; }

    public bool IsActive { get; init; } = true;
}

public sealed record CustomerDetails(
    int Id,
    string Code,
    string Name,
    string? Phone,
    string? Email,
    string? Address,
    decimal CreditLimit,
    bool IsActive,
    DateTime CreatedAtLocal);

public static class CustomerLimits
{
    public const int CodeLength = 20;
    public const int NameLength = 150;
    public const int AddressLength = 500;
    public const decimal MaxCreditLimit = 10_000_000m;
    public const int LookupResults = 10;
}
