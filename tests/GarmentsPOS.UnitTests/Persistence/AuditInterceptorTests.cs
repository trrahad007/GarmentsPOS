using System.Text.Json;
using GarmentsPOS.Domain.Administration;
using GarmentsPOS.Infrastructure.Persistence;
using GarmentsPOS.UnitTests.Support;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.UnitTests.Persistence;

public sealed class AuditInterceptorTests : IDisposable
{
    private readonly SqliteTestDatabase _db = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task Adding_an_auditable_entity_stamps_creation_and_writes_a_create_log_with_the_generated_key()
    {
        int id;
        await using (var context = _db.CreateContext())
        {
            var product = new TestProduct { Name = "Oxford Shirt", Price = 1450m };
            context.TestProducts.Add(product);
            await context.SaveChangesAsync(_ct);
            id = product.Id;
        }

        await using var verify = _db.CreateContext();
        var saved = await verify.TestProducts.SingleAsync(_ct);
        Assert.Equal(_db.Clock.UtcNow, saved.CreatedAt);
        Assert.Equal("user-1", saved.CreatedById);
        Assert.Null(saved.UpdatedAt);

        var log = await verify.AuditLogs.SingleAsync(_ct);
        Assert.Equal(AuditAction.Create, log.Action);
        Assert.Equal(nameof(TestProduct), log.EntityName);
        Assert.Equal(id.ToString(System.Globalization.CultureInfo.InvariantCulture), log.EntityId);
        Assert.Equal("user-1", log.UserId);
        Assert.Equal("tester", log.UserName);
        Assert.Equal("127.0.0.1", log.IpAddress);
        Assert.Equal("corr-1", log.CorrelationId);
        Assert.Null(log.OldValues);

        using var newValues = JsonDocument.Parse(log.NewValues!);
        Assert.Equal("Oxford Shirt", newValues.RootElement.GetProperty("Name").GetString());
        Assert.Equal(id, newValues.RootElement.GetProperty("Id").GetInt32());
        Assert.False(newValues.RootElement.TryGetProperty("CreatedAt", out _), "audit stamps are not repeated in the snapshot");
    }

    [Fact]
    public async Task Updating_stamps_the_change_and_logs_only_changed_values()
    {
        await SeedProductAsync("Polo", 900m);
        var createdAt = _db.Clock.UtcNow;
        _db.Clock.UtcNow = createdAt.AddHours(2);
        _db.User.UserId = "user-2";

        await using (var context = _db.CreateContext())
        {
            var product = await context.TestProducts.SingleAsync(_ct);
            product.Price = 950m;
            product.CreatedAt = DateTime.UnixEpoch; // tampering must be ignored
            await context.SaveChangesAsync(_ct);
        }

        await using var verify = _db.CreateContext();
        var saved = await verify.TestProducts.SingleAsync(_ct);
        Assert.Equal(950m, saved.Price);
        Assert.Equal(createdAt, saved.CreatedAt);
        Assert.Equal("user-1", saved.CreatedById);
        Assert.Equal(createdAt.AddHours(2), saved.UpdatedAt);
        Assert.Equal("user-2", saved.UpdatedById);

        var log = await verify.AuditLogs.SingleAsync(l => l.Action == AuditAction.Update, _ct);
        using var oldValues = JsonDocument.Parse(log.OldValues!);
        using var newValues = JsonDocument.Parse(log.NewValues!);
        Assert.Equal(["Price"], oldValues.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal(["Price"], newValues.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal(900m, oldValues.RootElement.GetProperty("Price").GetDecimal());
        Assert.Equal(950m, newValues.RootElement.GetProperty("Price").GetDecimal());
    }

    [Fact]
    public async Task Update_that_marks_every_property_modified_logs_only_real_changes()
    {
        await SeedProductAsync("Polo", 900m);

        await using (var context = _db.CreateContext())
        {
            var product = await context.TestProducts.SingleAsync(_ct);
            product.Name = "Polo Shirt";
            context.TestProducts.Update(product); // marks every property as modified, like Identity's user store
            await context.SaveChangesAsync(_ct);
        }

        await using var verify = _db.CreateContext();
        var log = await verify.AuditLogs.SingleAsync(l => l.Action == AuditAction.Update, _ct);
        Assert.Equal("""{"Name":"Polo"}""", log.OldValues);
        Assert.Equal("""{"Name":"Polo Shirt"}""", log.NewValues);
    }

    [Fact]
    public async Task Saving_without_real_changes_writes_no_update_log()
    {
        await SeedProductAsync("Polo", 900m);

        await using (var context = _db.CreateContext())
        {
            var product = await context.TestProducts.SingleAsync(_ct);
            product.Price = 900m;
            await context.SaveChangesAsync(_ct);
        }

        await using var verify = _db.CreateContext();
        Assert.Equal(1, await verify.AuditLogs.CountAsync(_ct));
    }

    [Fact]
    public async Task Removing_a_soft_deletable_entity_keeps_the_row_hides_it_and_logs_a_soft_delete()
    {
        await SeedProductAsync("Denim Jacket", 3200m);

        await using (var context = _db.CreateContext())
        {
            context.TestProducts.Remove(await context.TestProducts.SingleAsync(_ct));
            await context.SaveChangesAsync(_ct);
        }

        await using var verify = _db.CreateContext();
        Assert.Empty(await verify.TestProducts.ToListAsync(_ct));

        var hidden = await verify.TestProducts.IgnoreQueryFilters([AppDbContext.SoftDeleteFilter]).SingleAsync(_ct);
        Assert.True(hidden.IsDeleted);
        Assert.Equal(_db.Clock.UtcNow, hidden.DeletedAt);
        Assert.Equal("user-1", hidden.DeletedById);

        var log = await verify.AuditLogs.SingleAsync(l => l.Action == AuditAction.SoftDelete, _ct);
        Assert.Contains("\"IsDeleted\":true", log.NewValues, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Deleting_a_financial_record_is_refused_and_nothing_is_saved()
    {
        await using (var context = _db.CreateContext())
        {
            context.TestPayments.Add(new TestPayment { Amount = 500m });
            await context.SaveChangesAsync(_ct);
        }

        await using (var context = _db.CreateContext())
        {
            context.TestPayments.Remove(await context.TestPayments.SingleAsync(_ct));
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync(_ct));
            Assert.Contains("cannot be deleted", error.Message, StringComparison.Ordinal);
        }

        await using var verify = _db.CreateContext();
        Assert.Equal(1, await verify.TestPayments.CountAsync(_ct));
        Assert.Equal(1, await verify.AuditLogs.CountAsync(_ct));
    }

    [Fact]
    public async Task Entities_that_are_not_auditable_are_not_logged()
    {
        await using (var context = _db.CreateContext())
        {
            context.Notes.Add(new TestNote { Text = "internal" });
            await context.SaveChangesAsync(_ct);
        }

        await using var verify = _db.CreateContext();
        Assert.Empty(await verify.AuditLogs.ToListAsync(_ct));
    }

    [Fact]
    public async Task Changes_inside_a_caller_transaction_are_rolled_back_together_with_their_audit_rows()
    {
        await using (var context = _db.CreateContext())
        {
            await using var transaction = await context.Database.BeginTransactionAsync(_ct);
            context.TestProducts.Add(new TestProduct { Name = "Panjabi", Price = 2500m });
            await context.SaveChangesAsync(_ct);
            await transaction.RollbackAsync(_ct);
        }

        await using var verify = _db.CreateContext();
        Assert.Empty(await verify.TestProducts.IgnoreQueryFilters().ToListAsync(_ct));
        Assert.Empty(await verify.AuditLogs.ToListAsync(_ct));
    }

    [Fact]
    public void Synchronous_save_applies_the_same_rules()
    {
        using (var context = _db.CreateContext())
        {
            context.TestProducts.Add(new TestProduct { Name = "Kurti", Price = 1800m });
            context.SaveChanges();
        }

        using var verify = _db.CreateContext();
        Assert.Equal(_db.Clock.UtcNow, verify.TestProducts.Single().CreatedAt);
        Assert.Equal(AuditAction.Create, verify.AuditLogs.Single().Action);
    }

    private async Task SeedProductAsync(string name, decimal price)
    {
        await using var context = _db.CreateContext();
        context.TestProducts.Add(new TestProduct { Name = name, Price = price });
        await context.SaveChangesAsync(_ct);
    }
}
