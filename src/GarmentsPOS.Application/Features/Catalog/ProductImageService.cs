using GarmentsPOS.Application.Common.Files;
using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Catalog;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.Catalog;

/// <summary>A product photo as pages show it.</summary>
public sealed record ProductImageView(int Id, int? ColorId, string? ColorName, bool IsPrimary);

/// <summary>An uploaded photo. <paramref name="Length"/> is the upload's size in bytes as received by the server.</summary>
public sealed record ProductImageUpload(Stream Content, long Length, int? ColorId);

/// <summary>A stored photo ready to send.</summary>
public sealed record ProductImageFile(Stream Content, string ContentType);

/// <summary>
/// Product photos (CAT-04): JPEG, PNG or WebP up to <see cref="MaxBytes"/>, at most <see cref="MaxImages"/> per product,
/// optionally tagged with one of the product's colours. The first photo is the primary one (product list, POS) until
/// another is chosen. Changes need <c>catalog.manage</c>, checked here.
/// </summary>
public sealed class ProductImageService(IApplicationDbContext db, ICurrentUser currentUser, IFileStorage storage)
{
    public const long MaxBytes = 2 * 1024 * 1024;
    public const int MaxImages = 8;
    public const string Folder = "products";

    private static readonly Error NotAllowed = new("image.not_allowed", "You don't have permission to change product photos.");
    private static readonly Error ProductNotFound = new("image.product_not_found", "That product no longer exists.");
    private static readonly Error ImageNotFound = new("image.not_found", "That photo no longer exists.");

    private bool CanManage => currentUser.HasPermission(Permissions.Catalog.Manage);

    /// <summary>The product's photos, primary first, then in upload order.</summary>
    public async Task<IReadOnlyList<ProductImageView>> ListAsync(int productId, CancellationToken cancellationToken = default) =>
        await db.ProductImages.AsNoTracking().Where(i => i.ProductId == productId)
            .OrderByDescending(i => i.IsPrimary).ThenBy(i => i.SortOrder).ThenBy(i => i.Id)
            .Select(i => new ProductImageView(i.Id, i.ColorId, i.Color == null ? null : i.Color.Name, i.IsPrimary))
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    /// <summary>Opens a photo for sending; null if it (or its product) is gone.</summary>
    public async Task<ProductImageFile?> OpenAsync(int imageId, CancellationToken cancellationToken = default)
    {
        var key = await db.ProductImages.AsNoTracking().Where(i => i.Id == imageId && !i.Product!.IsDeleted)
            .Select(i => i.FilePath).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (key is null || ImageFiles.ForKey(key) is not { } format)
        {
            return null;
        }

        return storage.OpenRead(key) is { } stream ? new ProductImageFile(stream, format.ContentType) : null;
    }

    public async Task<Result<int>> AddAsync(int productId, ProductImageUpload upload, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(upload);
        if (!CanManage)
        {
            return Result<int>.Fail(NotAllowed);
        }

        if (!await db.Products.AnyAsync(p => p.Id == productId, cancellationToken).ConfigureAwait(false))
        {
            return Result<int>.Fail(ProductNotFound);
        }

        if (upload.Length <= 0)
        {
            return Result<int>.Fail("image.empty", "Choose a photo to upload.");
        }

        if (upload.Length > MaxBytes)
        {
            return Result<int>.Fail("image.too_large", $"Photos can be up to {MaxBytes / 1024 / 1024} MB. Make this one smaller and try again.");
        }

        // Read the whole upload (bounded above) so the type check and the stored bytes are the same bytes.
        using var buffer = new MemoryStream();
        await CopyAtMostAsync(upload.Content, buffer, MaxBytes + 1, cancellationToken).ConfigureAwait(false);
        if (buffer.Length > MaxBytes)
        {
            return Result<int>.Fail("image.too_large", $"Photos can be up to {MaxBytes / 1024 / 1024} MB. Make this one smaller and try again.");
        }

        if (ImageFiles.Detect(buffer.GetBuffer().AsSpan(0, (int)Math.Min(buffer.Length, ImageFiles.HeaderLength))) is not { } format)
        {
            return Result<int>.Fail("image.type", "Upload a JPEG, PNG or WebP photo.");
        }

        if (upload.ColorId is { } colorId
            && !await db.ProductVariants.AnyAsync(v => v.ProductId == productId && v.ColorId == colorId, cancellationToken).ConfigureAwait(false))
        {
            return Result<int>.Fail("image.color", "Choose one of this product's colours, or none.");
        }

        var existing = await db.ProductImages.Where(i => i.ProductId == productId)
            .Select(i => new { i.SortOrder, i.IsPrimary }).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (existing.Count >= MaxImages)
        {
            return Result<int>.Fail("image.limit", $"A product can have up to {MaxImages} photos. Remove one first.");
        }

        buffer.Position = 0;
        var key = await storage.SaveAsync(Folder, format.Extension, buffer, cancellationToken).ConfigureAwait(false);
        var image = new ProductImage
        {
            ProductId = productId,
            ColorId = upload.ColorId,
            FilePath = key,
            IsPrimary = !existing.Any(i => i.IsPrimary),
            SortOrder = existing.Count == 0 ? 1 : existing.Max(i => i.SortOrder) + 1,
        };
        db.ProductImages.Add(image);
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // No row points at the file: don't leave it behind.
            await storage.DeleteAsync(key, CancellationToken.None).ConfigureAwait(false);
            throw;
        }

        return Result<int>.Success(image.Id);
    }

    /// <summary>Makes a photo the product's primary one.</summary>
    public async Task<Result> SetPrimaryAsync(int productId, int imageId, CancellationToken cancellationToken = default)
    {
        if (!CanManage)
        {
            return Result.Fail(NotAllowed);
        }

        var images = await db.ProductImages.Where(i => i.ProductId == productId && !i.Product!.IsDeleted)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        if (!images.Any(i => i.Id == imageId))
        {
            return Result.Fail(ImageNotFound);
        }

        foreach (var image in images)
        {
            image.IsPrimary = image.Id == imageId;
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    /// <summary>Deletes a photo and its file. If it was the primary one, the next photo takes over.</summary>
    public async Task<Result> RemoveAsync(int productId, int imageId, CancellationToken cancellationToken = default)
    {
        if (!CanManage)
        {
            return Result.Fail(NotAllowed);
        }

        var images = await db.ProductImages.Where(i => i.ProductId == productId && !i.Product!.IsDeleted)
            .OrderBy(i => i.SortOrder).ThenBy(i => i.Id)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        if (images.Find(i => i.Id == imageId) is not { } removed)
        {
            return Result.Fail(ImageNotFound);
        }

        db.ProductImages.Remove(removed);
        if (removed.IsPrimary && images.Find(i => i.Id != imageId) is { } next)
        {
            next.IsPrimary = true;
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await storage.DeleteAsync(removed.FilePath, CancellationToken.None).ConfigureAwait(false);
        return Result.Success();
    }

    private static async Task CopyAtMostAsync(Stream source, Stream target, long limit, CancellationToken cancellationToken)
    {
        var chunk = new byte[81920];
        long total = 0;
        int read;
        while (total < limit && (read = await source.ReadAsync(chunk.AsMemory(0, (int)Math.Min(chunk.Length, limit - total)), cancellationToken).ConfigureAwait(false)) > 0)
        {
            await target.WriteAsync(chunk.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            total += read;
        }
    }
}
