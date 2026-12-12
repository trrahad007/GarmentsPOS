using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.UnitTests.Support;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.UnitTests.Catalog;

public sealed class ReferenceDataSeederTests : IAsyncLifetime
{
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public async Task Seeding_twice_creates_the_starter_catalog_once()
    {
        await _host.ReferenceSeeder.SeedAsync(_ct);
        await _host.ReferenceSeeder.SeedAsync(_ct);

        Assert.Equal(23, await _host.Db.Sizes.CountAsync(_ct));
        Assert.Equal(16, await _host.Db.Colors.CountAsync(_ct));
        Assert.Equal(4, await _host.Db.ItemGroups.CountAsync(_ct));
        Assert.Equal(17, await _host.Db.Categories.CountAsync(_ct));
    }

    [Fact]
    public async Task Sizes_are_ordered_within_their_scale()
    {
        await _host.ReferenceSeeder.SeedAsync(_ct);

        var letters = await _host.Db.Sizes.Where(s => s.SizeGroup == SizeGroup.Alpha).OrderBy(s => s.SortOrder).Select(s => s.Name).ToListAsync(_ct);

        Assert.Equal(["XS", "S", "M", "L", "XL", "XXL", "3XL"], letters);
    }

    [Fact]
    public async Task Entries_the_shop_removed_are_not_recreated()
    {
        await _host.ReferenceSeeder.SeedAsync(_ct);
        var maroon = await _host.Db.Colors.SingleAsync(c => c.Name == "Maroon", _ct);
        var result = await _host.Catalog.DeleteAsync(GarmentsPOS.Application.Features.Catalog.LookupKind.Colors, maroon.Id, _ct);
        Assert.True(result.IsSuccess);

        await _host.ReferenceSeeder.SeedAsync(_ct);

        Assert.False(await _host.Db.Colors.AnyAsync(c => c.Name == "Maroon", _ct));
    }

    [Fact]
    public async Task Trouser_categories_use_waist_sizes()
    {
        await _host.ReferenceSeeder.SeedAsync(_ct);

        var jeans = await _host.Db.Categories.Include(c => c.ItemGroup).SingleAsync(c => c.Name == "Jeans", _ct);

        Assert.Equal(SizeGroup.Waist, jeans.SizeGroup);
        Assert.Equal("Menswear", jeans.ItemGroup!.Name);
    }
}
