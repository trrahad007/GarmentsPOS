using GarmentsPOS.Application.Common.Interfaces;

namespace GarmentsPOS.Application.Features.People;

public enum ActiveFilter
{
    All,
    Active,
    Inactive,
}

public sealed record SupplierQuery(string? Search = null, ActiveFilter Status = ActiveFilter.All, int? Page = null, int? PageSize = null, bool Owed = false);

public sealed record SupplierRow(
    int Id,
    string Code,
    string Name,
    string? CompanyName,
    string? ContactPerson,
    string? Phone,
    string? Email,
    int PaymentTermsDays,
    bool IsActive,
    int PortalAccounts);

public sealed record SupplierInput
{
    /// <summary>Leave empty on a new supplier to get the next SUP-#### code. Fixed once created.</summary>
    public string? Code { get; init; }

    public string Name { get; init; } = string.Empty;

    public string? CompanyName { get; init; }

    public string? ContactPerson { get; init; }

    public string? Phone { get; init; }

    public string? Email { get; init; }

    public string? Address { get; init; }

    public int PaymentTermsDays { get; init; }

    public bool IsActive { get; init; } = true;
}

public sealed record SupplierDetails(
    int Id,
    string Code,
    string Name,
    string? CompanyName,
    string? ContactPerson,
    string? Phone,
    string? Email,
    string? Address,
    int PaymentTermsDays,
    bool IsActive,
    DateTime CreatedAtLocal,
    IReadOnlyList<PortalAccount> PortalAccounts);

public static class SupplierLimits
{
    public const int CodeLength = 20;
    public const int NameLength = 150;
    public const int ContactLength = 150;
    public const int PhoneLength = 20;
    public const int EmailLength = 256;
    public const int AddressLength = 500;
    public const int MaxPaymentTermsDays = 365;
}
