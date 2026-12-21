using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Catalog;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.Catalog;

/// <summary>
/// Products and their size × colour variants: SKUs are generated, barcodes and SKUs never repeat (not even after
/// removal), and selling prices can only be changed by users holding <c>catalog.prices.edit</c>.
/// Endpoint permissions (catalog.view / manage / variants.manage) are enforced by the controllers.
/// </summary>
public sealed class ProductService(IApplicationDbContext db, ICurrentUser currentUser)
{
    public const int MaxVariantsPerGeneration = 200;
    public const int MaxReorderLevel = 100_000;

    public async Task<PagedResult<ProductRow>> ListAsync(ProductQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var products = db.Products.AsNoTracking();

        var search = query.Search?.Trim();
        if (!string.IsNullOrEmpty(search))
        {
            products = products.Where(p => p.Name.Contains(search) || p.StyleCode.Contains(search)
                || p.Variants.Any(v => !v.IsDeleted && (v.Sku.Contains(search) || v.Barcode == search)));
        }

        if (query.CategoryId is { } categoryId)
        {
            products = products.Where(p => p.CategoryId == categoryId);
        }

        products = query.Status switch
        {
            ProductStatusFilter.Active => products.Where(p => p.IsActive),
            ProductStatusFilter.Inactive => products.Where(p => !p.IsActive),
            _ => products,
        };

        return await products
            .OrderBy(p => p.Name).ThenBy(p => p.StyleCode)
            .Select(p => new ProductRow(
                p.Id,
                p.Name,
                p.StyleCode,
                p.Category!.Name,
                p.Category.ItemGroup!.Name,
                p.Brand == null ? null : p.Brand.Name,
                p.Variants.Count(v => !v.IsDeleted),
                p.Variants.Where(v => !v.IsDeleted).Min(v => (decimal?)v.SellingPrice),
                p.Variants.Where(v => !v.IsDeleted).Max(v => (decimal?)v.SellingPrice),
                p.DefaultSellingPrice,
                p.IsActive,
                p.Images.OrderByDescending(i => i.IsPrimary).ThenBy(i => i.SortOrder).ThenBy(i => i.Id).Select(i => (int?)i.Id).FirstOrDefault()))
            .ToPagedResultAsync(new PageRequest(query.Page, query.PageSize), cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<ProductFormOptions> FormOptionsAsync(int? currentCategoryId = null, int? currentBrandId = null, CancellationToken cancellationToken = default)
    {
        var categories = await db.Categories.AsNoTracking()
            .Where(c => (c.IsActive && c.ItemGroup!.IsActive) || c.Id == currentCategoryId)
            .OrderBy(c => c.ItemGroup!.SortOrder).ThenBy(c => c.ItemGroup!.Name).ThenBy(c => c.Name)
            .Select(c => new CategoryOption(c.Id, c.Name, c.ItemGroup!.Name, c.SizeGroup))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var brands = await db.Brands.AsNoTracking()
            .Where(b => b.IsActive || b.Id == currentBrandId)
            .OrderBy(b => b.Name)
            .Select(b => new BrandOption(b.Id, b.Name))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return new ProductFormOptions(categories, brands);
    }

    public async Task<ProductInput?> GetForEditAsync(int id, CancellationToken cancellationToken = default) =>
        await db.Products.AsNoTracking().Where(p => p.Id == id)
            .Select(p => new ProductInput
            {
                Name = p.Name,
                StyleCode = p.StyleCode,
                CategoryId = p.CategoryId,
                BrandId = p.BrandId,
                Gender = p.Gender,
                Description = p.Description,
                DefaultSellingPrice = p.DefaultSellingPrice,
                IsActive = p.IsActive,
            })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);

    public async Task<ProductDetails?> GetDetailsAsync(int id, CancellationToken cancellationToken = default)
    {
        var product = await db.Products.AsNoTracking().Where(p => p.Id == id)
            .Select(p => new
            {
                p.Id, p.Name, p.StyleCode, CategoryName = p.Category!.Name, ItemGroupName = p.Category.ItemGroup!.Name,
                p.Category.SizeGroup, BrandName = p.Brand == null ? null : p.Brand.Name, p.Gender, p.Description,
                p.DefaultSellingPrice, p.IsActive,
            })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (product is null)
        {
            return null;
        }

        var variants = await db.ProductVariants.AsNoTracking().Where(v => v.ProductId == id)
            .OrderBy(v => v.Color!.Name).ThenBy(v => v.Size!.SortOrder).ThenBy(v => v.Size!.Name)
            .Select(v => new VariantRow(v.Id, v.SizeId, v.Size!.Name, v.ColorId, v.Color!.Name, v.Color.HexCode, v.Sku, v.Barcode,
                v.SellingPrice, v.AverageCost, v.ReorderLevel, v.IsActive))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var sizes = await db.Sizes.AsNoTracking().Where(s => s.IsActive && s.SizeGroup == product.SizeGroup)
            .OrderBy(s => s.SortOrder).ThenBy(s => s.Name).Select(s => new OptionChoice(s.Id, s.Name, null))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var colors = await db.Colors.AsNoTracking().Where(c => c.IsActive)
            .OrderBy(c => c.Name).Select(c => new OptionChoice(c.Id, c.Name, c.HexCode))
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        return new ProductDetails(product.Id, product.Name, product.StyleCode, product.CategoryName, product.ItemGroupName, product.SizeGroup,
            product.BrandName, product.Gender, product.Description, product.DefaultSellingPrice, product.IsActive, variants, sizes, colors);
    }

    /// <summary>Creates (id null) or updates a product. Returns its id.</summary>
    public async Task<Result<int>> SaveAsync(int? id, ProductInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var name = input.Name?.Trim() ?? string.Empty;
        var styleCode = ProductCodes.NormalizeStyleCode(input.StyleCode);
        var description = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim();

        Product? product = null;
        if (id is { } existingId)
        {
            product = await db.Products.Include(p => p.Category).SingleOrDefaultAsync(p => p.Id == existingId, cancellationToken).ConfigureAwait(false);
            if (product is null)
            {
                return Result<int>.Fail(ProductNotFound);
            }
        }

        if (name.Length is 0 or > 150)
        {
            return Result<int>.Fail("product.name", name.Length == 0 ? "Enter the product name." : "Use 150 characters or fewer for the name.");
        }

        if (!ProductCodes.IsValidStyleCode(styleCode))
        {
            return Result<int>.Fail("product.style_code", "Use 2–30 capital letters, digits and single hyphens for the style code, for example TSH-0012.");
        }

        if (await db.Products.IgnoreQueryFilters().AnyAsync(p => p.StyleCode == styleCode && p.Id != id, cancellationToken).ConfigureAwait(false))
        {
            return Result<int>.Fail("product.style_code_taken", $"The style code {styleCode} is already used by another product (style codes are never reused).");
        }

        if (description is { Length: > 1000 })
        {
            return Result<int>.Fail("product.description", "Use 1000 characters or fewer for the description.");
        }

        if (!Enum.IsDefined(input.Gender))
        {
            return Result<int>.Fail("product.gender", "Choose who the product is for.");
        }

        if (PriceError(input.DefaultSellingPrice) is { } priceError)
        {
            return Result<int>.Fail(priceError);
        }

        var category = input.CategoryId is { } categoryId
            ? await db.Categories.Include(c => c.ItemGroup).SingleOrDefaultAsync(c => c.Id == categoryId, cancellationToken).ConfigureAwait(false)
            : null;
        if (category is null || (category.Id != product?.CategoryId && (!category.IsActive || !category.ItemGroup!.IsActive)))
        {
            return Result<int>.Fail("product.category", "Choose an active category.");
        }

        if (input.BrandId is { } brandId)
        {
            var brand = await db.Brands.SingleOrDefaultAsync(b => b.Id == brandId, cancellationToken).ConfigureAwait(false);
            if (brand is null || (brand.Id != product?.BrandId && !brand.IsActive))
            {
                return Result<int>.Fail("product.brand", "Choose an active brand, or leave the brand empty.");
            }
        }

        if (product is not null)
        {
            var hasVariants = await db.ProductVariants.AnyAsync(v => v.ProductId == product.Id, cancellationToken).ConfigureAwait(false);
            if (hasVariants && styleCode != product.StyleCode)
            {
                return Result<int>.Fail("product.style_code_locked", "The style code can't change once the product has variants, because it is part of every SKU.");
            }

            if (hasVariants && category.SizeGroup != product.Category!.SizeGroup)
            {
                return Result<int>.Fail("product.size_scale_locked", "This product has variants in another size scale. Choose a category with the same size scale.");
            }

            if (product.DefaultSellingPrice != input.DefaultSellingPrice && !currentUser.HasPermission(Permissions.Catalog.PricesEdit))
            {
                return Result<int>.Fail(NoPricePermission);
            }
        }
        else
        {
            product = new Product { Name = name, StyleCode = styleCode };
            db.Products.Add(product);
        }

        product.Name = name;
        product.StyleCode = styleCode;
        product.CategoryId = category.Id;
        product.BrandId = input.BrandId;
        product.Gender = input.Gender;
        product.Description = description;
        product.DefaultSellingPrice = input.DefaultSellingPrice;
        product.IsActive = input.IsActive;

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result<int>.Success(product.Id);
    }

    /// <summary>Removes a product and its variants (soft delete; SKUs and barcodes stay reserved).</summary>
    public async Task<Result> DeleteAsync(int id, CancellationToken cancellationToken = default)
    {
        var product = await db.Products.Include(p => p.Variants).SingleOrDefaultAsync(p => p.Id == id, cancellationToken).ConfigureAwait(false);
        if (product is null)
        {
            return Result.Fail(ProductNotFound);
        }

        var variantIds = product.Variants.Select(v => v.Id).ToList();
        if (await HasStockHistoryAsync(variantIds, cancellationToken).ConfigureAwait(false))
        {
            return Result.Fail(new Error("product.has_stock", "This product has stock, stock history or purchase orders, so it can't be removed. Switch it off instead; its history stays."));
        }

        foreach (var variant in product.Variants)
        {
            db.ProductVariants.Remove(variant);
        }

        db.Products.Remove(product);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    /// <summary>Creates a variant for every chosen size × colour that the product doesn't have yet. Returns how many were created.</summary>
    public async Task<Result<int>> GenerateVariantsAsync(int productId, GenerateVariantsInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var product = await db.Products.Include(p => p.Category).SingleOrDefaultAsync(p => p.Id == productId, cancellationToken).ConfigureAwait(false);
        if (product is null)
        {
            return Result<int>.Fail(ProductNotFound);
        }

        var sizeIds = input.SizeIds.Distinct().ToList();
        var colorIds = input.ColorIds.Distinct().ToList();
        if (sizeIds.Count == 0 || colorIds.Count == 0)
        {
            return Result<int>.Fail("variant.choose", "Choose at least one size and one colour.");
        }

        if (sizeIds.Count * colorIds.Count > MaxVariantsPerGeneration)
        {
            return Result<int>.Fail("variant.too_many", $"Create at most {MaxVariantsPerGeneration} variants at a time.");
        }

        if (input.ReorderLevel is < 0 or > MaxReorderLevel)
        {
            return Result<int>.Fail("variant.reorder", $"Reorder level must be between 0 and {MaxReorderLevel}.");
        }

        var price = input.SellingPrice ?? product.DefaultSellingPrice;
        if (PriceError(price) is { } priceError)
        {
            return Result<int>.Fail(priceError);
        }

        if (price != product.DefaultSellingPrice && !currentUser.HasPermission(Permissions.Catalog.PricesEdit))
        {
            return Result<int>.Fail(NoPricePermission);
        }

        var sizes = await db.Sizes.Where(s => sizeIds.Contains(s.Id) && s.IsActive && s.SizeGroup == product.Category!.SizeGroup)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var colors = await db.Colors.Where(c => colorIds.Contains(c.Id) && c.IsActive).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (sizes.Count != sizeIds.Count || colors.Count != colorIds.Count)
        {
            return Result<int>.Fail("variant.options", "Some sizes or colours are no longer available for this product. Reload the page and choose again.");
        }

        var existing = await db.ProductVariants.Where(v => v.ProductId == productId)
            .Select(v => new { v.SizeId, v.ColorId }).ToListAsync(cancellationToken).ConfigureAwait(false);
        var existingCombos = existing.Select(e => (e.SizeId, e.ColorId)).ToHashSet();

        var stylePrefix = product.StyleCode + "-";
        var takenSkus = (await db.ProductVariants.IgnoreQueryFilters().Where(v => v.Sku.StartsWith(stylePrefix))
            .Select(v => v.Sku).ToListAsync(cancellationToken).ConfigureAwait(false)).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var created = 0;
        foreach (var color in colors.OrderBy(c => c.Name))
        {
            foreach (var size in sizes.OrderBy(s => s.SortOrder))
            {
                if (!existingCombos.Add((size.Id, color.Id)))
                {
                    continue;
                }

                var sku = UniqueSku(ProductCodes.Sku(product.StyleCode, color.Name, size.Name), takenSkus);
                db.ProductVariants.Add(new ProductVariant
                {
                    ProductId = product.Id,
                    SizeId = size.Id,
                    ColorId = color.Id,
                    Sku = sku,
                    SellingPrice = price,
                    ReorderLevel = input.ReorderLevel,
                });
                created++;
            }
        }

        if (created > 0)
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return Result<int>.Success(created);
    }

    public async Task<VariantEditView?> GetVariantAsync(int productId, int variantId, CancellationToken cancellationToken = default) =>
        await db.ProductVariants.AsNoTracking().Where(v => v.Id == variantId && v.ProductId == productId)
            .Select(v => new VariantEditView(v.ProductId, v.Product!.Name, v.Product.StyleCode, v.Id, v.Sku, v.Size!.Name, v.Color!.Name, v.AverageCost,
                new VariantInput { SellingPrice = v.SellingPrice, Barcode = v.Barcode, ReorderLevel = v.ReorderLevel, IsActive = v.IsActive, Version = v.Version }))
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);

    public async Task<Result> UpdateVariantAsync(int productId, int variantId, VariantInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var variant = await db.ProductVariants.SingleOrDefaultAsync(v => v.Id == variantId && v.ProductId == productId, cancellationToken).ConfigureAwait(false);
        if (variant is null)
        {
            return Result.Fail("variant.not_found", "That variant no longer exists. It may have been removed by someone else.");
        }

        if (variant.Version != input.Version)
        {
            return Result.Fail(ChangedElsewhere);
        }

        if (PriceError(input.SellingPrice) is { } priceError)
        {
            return Result.Fail(priceError);
        }

        if (input.SellingPrice != variant.SellingPrice && !currentUser.HasPermission(Permissions.Catalog.PricesEdit))
        {
            return Result.Fail(NoPricePermission);
        }

        if (input.ReorderLevel is < 0 or > MaxReorderLevel)
        {
            return Result.Fail("variant.reorder", $"Reorder level must be between 0 and {MaxReorderLevel}.");
        }

        var barcode = string.IsNullOrWhiteSpace(input.Barcode) ? null : input.Barcode.Trim();
        if (barcode is not null)
        {
            if (!ProductCodes.IsValidBarcode(barcode))
            {
                return Result.Fail("variant.barcode", "Use 4–50 letters, digits or hyphens for the barcode.");
            }

            if (await db.ProductVariants.IgnoreQueryFilters().AnyAsync(v => v.Barcode == barcode && v.Id != variantId, cancellationToken).ConfigureAwait(false))
            {
                return Result.Fail("variant.barcode_taken", $"The barcode {barcode} already belongs to another item (barcodes are never reused).");
            }
        }

        variant.SellingPrice = input.SellingPrice;
        variant.Barcode = barcode;
        variant.ReorderLevel = input.ReorderLevel;
        variant.IsActive = input.IsActive;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    /// <summary>Removes one variant (soft delete; its SKU and barcode stay reserved).</summary>
    public async Task<Result> RemoveVariantAsync(int productId, int variantId, CancellationToken cancellationToken = default)
    {
        var variant = await db.ProductVariants.SingleOrDefaultAsync(v => v.Id == variantId && v.ProductId == productId, cancellationToken).ConfigureAwait(false);
        if (variant is null)
        {
            return Result.Fail("variant.not_found", "That variant no longer exists. It may have been removed by someone else.");
        }

        if (await HasStockHistoryAsync([variant.Id], cancellationToken).ConfigureAwait(false))
        {
            return Result.Fail("variant.has_stock", $"{variant.Sku} has stock, stock history or purchase orders, so it can't be removed. Switch it off instead; its history stays.");
        }

        db.ProductVariants.Remove(variant);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    /// <summary>Gives every variant of the product that has no barcode an in-store EAN-13. Returns how many were assigned.</summary>
    public async Task<Result<int>> AssignInternalBarcodesAsync(int productId, CancellationToken cancellationToken = default)
    {
        var variants = await db.ProductVariants.Where(v => v.ProductId == productId && v.Barcode == null)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        if (variants.Count == 0)
        {
            return Result<int>.Success(0);
        }

        var candidates = variants.ToDictionary(v => v.Id, v => ProductCodes.InternalEan13(v.Id));
        var codes = candidates.Values.ToList();
        var taken = (await db.ProductVariants.IgnoreQueryFilters().Where(v => v.Barcode != null && codes.Contains(v.Barcode))
            .Select(v => v.Barcode!).ToListAsync(cancellationToken).ConfigureAwait(false)).ToHashSet(StringComparer.Ordinal);

        var assigned = 0;
        foreach (var variant in variants.Where(v => !taken.Contains(candidates[v.Id])))
        {
            variant.Barcode = candidates[variant.Id];
            assigned++;
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result<int>.Success(assigned);
    }

    /// <summary>
    /// Any stock movement (sales and receipts all write one) or purchase order line means the variant appears in
    /// history and must stay.
    /// </summary>
    private async Task<bool> HasStockHistoryAsync(IReadOnlyCollection<int> variantIds, CancellationToken cancellationToken) =>
        variantIds.Count > 0
        && (await db.StockTransactions.AnyAsync(t => variantIds.Contains(t.VariantId), cancellationToken).ConfigureAwait(false)
            || await db.StockBalances.AnyAsync(b => variantIds.Contains(b.VariantId) && b.QuantityOnHand != 0, cancellationToken).ConfigureAwait(false)
            || await db.PurchaseOrderLines.AnyAsync(l => variantIds.Contains(l.VariantId), cancellationToken).ConfigureAwait(false));

    private static string UniqueSku(string sku, HashSet<string> taken)
    {
        var candidate = sku;
        for (var n = 2; !taken.Add(candidate); n++)
        {
            candidate = $"{sku}-{n}";
        }

        return candidate;
    }

    private static Error? PriceError(decimal price) =>
        price < 0 || price > ProductCodes.MaxPrice
            ? new Error("product.price", "Enter a price between 0 and 9,999,999.99.")
            : decimal.Round(price, 2) != price
                ? new Error("product.price_precision", "Prices can have at most 2 decimal places.")
                : null;

    private static readonly Error ProductNotFound = new("product.not_found", "That product no longer exists. It may have been removed by someone else.");

    private static readonly Error NoPricePermission = new("product.price_permission", "You don't have permission to change selling prices. Ask a manager.");

    private static readonly Error ChangedElsewhere = new("variant.changed", "Someone else changed this variant while you were editing it. Reload the page to see their changes, then make yours again.");
}
