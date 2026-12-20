using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Results;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.Inventory;

/// <summary>Finds current (not removed) variants by the SKU or barcode typed or scanned on a stock document.</summary>
internal static class VariantCodes
{
    public sealed record Found(int VariantId, string Sku);

    /// <summary>Resolves each code, in order; fails on the first code that matches no item.</summary>
    public static async Task<Result<IReadOnlyList<Found>>> ResolveAsync(IApplicationDbContext db, IReadOnlyList<string> codes, CancellationToken cancellationToken)
    {
        // SKUs are stored in capitals; text comparison is case-sensitive on some databases, so look up both spellings.
        var lookup = codes.SelectMany(c => new[] { c, c.ToUpperInvariant() }).Distinct(StringComparer.Ordinal).ToList();
        var variants = await db.ProductVariants.AsNoTracking()
            .Where(v => lookup.Contains(v.Sku) || (v.Barcode != null && lookup.Contains(v.Barcode)))
            .Select(v => new { v.Id, v.Sku, v.Barcode }).ToListAsync(cancellationToken).ConfigureAwait(false);
        var found = new List<Found>();
        foreach (var code in codes)
        {
            var variant = variants.FirstOrDefault(v => string.Equals(v.Sku, code, StringComparison.OrdinalIgnoreCase)
                || string.Equals(v.Barcode, code, StringComparison.OrdinalIgnoreCase));
            if (variant is null)
            {
                return Result<IReadOnlyList<Found>>.Fail("stockdoc.item", $"No item has the SKU or barcode \"{code}\".");
            }

            found.Add(new Found(variant.Id, variant.Sku));
        }

        return Result<IReadOnlyList<Found>>.Success(found);
    }
}
