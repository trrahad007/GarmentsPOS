namespace GarmentsPOS.Application.Common.Interfaces;

/// <summary>Who should receive messages: active logins by role or by supplier (Identity lives in Infrastructure).</summary>
public interface IUserDirectory
{
    Task<IReadOnlyList<string>> ActiveUserIdsInRoleAsync(string role, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<string>> ActiveUserIdsForSupplierAsync(int supplierId, CancellationToken cancellationToken = default);
}
