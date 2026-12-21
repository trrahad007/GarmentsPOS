namespace GarmentsPOS.Application.Common.Files;

/// <summary>An image format the app accepts, with the extension and content type it is stored and served with.</summary>
public sealed record ImageFormat(string Extension, string ContentType);

/// <summary>
/// Recognises accepted images by their first bytes, not by the file name or the browser's content type, so a renamed
/// HTML or SVG file can never be stored as an image. JPEG, PNG and WebP only.
/// </summary>
public static class ImageFiles
{
    /// <summary>Bytes needed by <see cref="Detect"/>.</summary>
    public const int HeaderLength = 12;

    public static readonly ImageFormat Jpeg = new("jpg", "image/jpeg");
    public static readonly ImageFormat Png = new("png", "image/png");
    public static readonly ImageFormat WebP = new("webp", "image/webp");

    private static readonly ImageFormat[] All = [Jpeg, Png, WebP];

    public static ImageFormat? Detect(ReadOnlySpan<byte> header)
    {
        if (header.Length >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF)
        {
            return Jpeg;
        }

        if (header.Length >= 8 && header[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }))
        {
            return Png;
        }

        if (header.Length >= 12 && header[..4].SequenceEqual("RIFF"u8) && header[8..12].SequenceEqual("WEBP"u8))
        {
            return WebP;
        }

        return null;
    }

    /// <summary>The format of a stored key (by its extension, which the server chose); null for anything else.</summary>
    public static ImageFormat? ForKey(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var extension = Path.GetExtension(key).TrimStart('.');
        return Array.Find(All, f => string.Equals(f.Extension, extension, StringComparison.Ordinal));
    }
}
