using GarmentsPOS.Infrastructure.Files;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace GarmentsPOS.UnitTests.Catalog;

public sealed class LocalFileStorageTests : IDisposable
{
    private readonly string _outer = Path.Combine(Path.GetTempPath(), $"gp-storage-{Guid.NewGuid():N}");

    private string Root => Path.Combine(_outer, "root");

    private string Secret => Path.Combine(_outer, "secrets.txt");
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private LocalFileStorage Storage => new(Options.Create(new FileStorageOptions { RootPath = Root }), NullLogger<LocalFileStorage>.Instance);

    public void Dispose()
    {
        if (Directory.Exists(_outer))
        {
            Directory.Delete(_outer, recursive: true);
        }
    }

    [Fact]
    public async Task Files_are_saved_read_and_deleted_under_generated_keys()
    {
        var key = await Storage.SaveAsync("products", "png", new MemoryStream([1, 2, 3]), _ct);

        Assert.Matches("^products/[0-9a-f]{32}\\.png$", key);
        using (var stream = Storage.OpenRead(key))
        {
            Assert.NotNull(stream);
            Assert.Equal(3, stream.Length);
        }

        await Storage.DeleteAsync(key, _ct);
        Assert.Null(Storage.OpenRead(key));
        await Storage.DeleteAsync(key, _ct); // missing file: no error
    }

    [Theory]
    [InlineData("../secrets.txt")]
    [InlineData("products/../../appsettings.json")]
    [InlineData("/etc/passwd")]
    [InlineData("products/notaguid.png")]
    [InlineData("")]
    public async Task Keys_that_are_not_storage_keys_never_reach_the_disk(string key)
    {
        Directory.CreateDirectory(Root);
        File.WriteAllText(Secret, "x");

        Assert.Null(Storage.OpenRead(key));
        await Storage.DeleteAsync(key, _ct);
        Assert.True(File.Exists(Secret));
    }
}
