using GarmentsPOS.UnitTests.Support;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.UnitTests.Persistence;

/// <summary>Round-trip checks for the model-wide conventions (docs/DATABASE_DESIGN.md §2).</summary>
public sealed class ConventionTests : IDisposable
{
    private readonly SqliteTestDatabase _db = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task DateTimes_are_stored_as_UTC_and_read_back_with_Utc_kind()
    {
        var local = new DateTime(2026, 12, 11, 18, 30, 0, DateTimeKind.Local);
        await using (var context = _db.CreateContext())
        {
            context.TestProducts.Add(new TestProduct { Name = "Saree", AvailableFrom = local });
            await context.SaveChangesAsync(_ct);
        }

        await using var verify = _db.CreateContext();
        var saved = await verify.TestProducts.SingleAsync(_ct);
        Assert.Equal(DateTimeKind.Utc, saved.CreatedAt.Kind);
        Assert.Equal(DateTimeKind.Utc, saved.AvailableFrom!.Value.Kind);
        Assert.Equal(local.ToUniversalTime(), saved.AvailableFrom.Value);
    }

    [Fact]
    public async Task Enums_are_stored_as_their_names()
    {
        await using (var context = _db.CreateContext())
        {
            context.TestProducts.Add(new TestProduct { Name = "Chino", Status = Support.TestStatus.Active });
            await context.SaveChangesAsync(_ct);
        }

        await using var command = _db.Connection.CreateCommand();
        command.CommandText = "SELECT Status FROM TestProducts";
        Assert.Equal("Active", await command.ExecuteScalarAsync(_ct));
    }
}
