using System.Text.RegularExpressions;
using GarmentsPOS.Application.Common.Files;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GarmentsPOS.Infrastructure.Files;

/// <summary>Where uploaded files are kept. The Web project defaults it to <c>App_Data/uploads</c> under the content root.</summary>
public sealed class FileStorageOptions
{
    public const string SectionName = "FileStorage";

    public string? RootPath { get; set; }
}

/// <summary>
/// Keeps files on the server's disk as <c>{root}/{folder}/{guid}.{extension}</c>. Keys are validated against that
/// exact shape before any disk access, so a key can never point outside the storage folder.
/// </summary>
public sealed partial class LocalFileStorage(IOptions<FileStorageOptions> options, ILogger<LocalFileStorage> logger) : IFileStorage
{
    private string Root => options.Value.RootPath is { Length: > 0 } root
        ? Path.GetFullPath(root)
        : throw new InvalidOperationException($"'{FileStorageOptions.SectionName}:RootPath' is not configured.");

    public async Task<string> SaveAsync(string folder, string extension, Stream content, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        var key = $"{folder}/{Guid.NewGuid():N}.{extension}";
        var path = PathFor(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        await content.CopyToAsync(file, cancellationToken).ConfigureAwait(false);
        return key;
    }

    public Stream? OpenRead(string key)
    {
        if (!KeyPattern().IsMatch(key ?? string.Empty))
        {
            return null;
        }

        var path = PathFor(key!);
        return File.Exists(path) ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true) : null;
    }

    public Task DeleteAsync(string key, CancellationToken cancellationToken = default)
    {
        if (!KeyPattern().IsMatch(key ?? string.Empty))
        {
            return Task.CompletedTask;
        }

        try
        {
            File.Delete(PathFor(key!));
        }
        catch (IOException ex)
        {
            // The database row is already gone; a leftover file is harmless and is logged for clean-up.
            logger.LogWarning(ex, "Could not delete stored file {Key}.", key);
        }

        return Task.CompletedTask;
    }

    private string PathFor(string key)
    {
        if (!KeyPattern().IsMatch(key))
        {
            throw new ArgumentException("Not a storage key.", nameof(key));
        }

        return Path.Combine(Root, key.Replace('/', Path.DirectorySeparatorChar));
    }

    [GeneratedRegex("^[a-z]{1,20}/[0-9a-f]{32}\\.[a-z0-9]{1,5}$", RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();
}
