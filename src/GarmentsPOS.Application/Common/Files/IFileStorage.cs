namespace GarmentsPOS.Application.Common.Files;

/// <summary>
/// Stores uploaded files (product photos, later inspection evidence) under server-chosen keys such as
/// <c>products/3f2a….jpg</c>. Files are served through authorized controllers, never as static files.
/// </summary>
public interface IFileStorage
{
    /// <summary>Saves <paramref name="content"/> as a new file in <paramref name="folder"/> and returns its key.</summary>
    Task<string> SaveAsync(string folder, string extension, Stream content, CancellationToken cancellationToken = default);

    /// <summary>Opens a stored file for reading; null when it doesn't exist.</summary>
    Stream? OpenRead(string key);

    /// <summary>Deletes a stored file if it exists. Never throws for a missing file.</summary>
    Task DeleteAsync(string key, CancellationToken cancellationToken = default);
}
