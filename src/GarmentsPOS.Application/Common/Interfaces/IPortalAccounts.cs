namespace GarmentsPOS.Application.Common.Interfaces;

/// <summary>A supplier-portal login, as shown to staff (no credentials).</summary>
public sealed record PortalAccount(string UserName, string FullName, string? Email, bool IsActive, DateTime? LastLoginAt);

/// <summary>Supplier-portal logins (Identity lives in Infrastructure). User management itself is PPL-04.</summary>
public interface IPortalAccounts
{
    Task<IReadOnlyDictionary<int, int>> CountBySupplierAsync(IReadOnlyCollection<int> supplierIds, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PortalAccount>> ForSupplierAsync(int supplierId, CancellationToken cancellationToken = default);
}
