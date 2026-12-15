using GarmentsPOS.Application.Common.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Common.Settings;

/// <summary>Typed access to the key/value Settings table. Missing keys use their defaults; the settings page is SYS-03.</summary>
public sealed class AppSettings(IApplicationDbContext db)
{
    /// <summary>When true, the person who created or submitted a purchase order can't approve it.</summary>
    public const string BlockPurchaseOrderSelfApproval = "Purchasing.BlockSelfApproval";

    public async Task<bool> GetBoolAsync(string key, bool defaultValue, CancellationToken cancellationToken = default)
    {
        var value = await db.Settings.AsNoTracking().Where(s => s.Key == key).Select(s => s.Value)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return bool.TryParse(value, out var parsed) ? parsed : defaultValue;
    }
}
