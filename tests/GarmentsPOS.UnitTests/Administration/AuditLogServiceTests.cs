using GarmentsPOS.Application.Features.Administration;
using GarmentsPOS.Application.Features.People;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Administration;
using GarmentsPOS.UnitTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.UnitTests.Administration;

/// <summary>Reading the audit log (SYS-01): who may see what, filters, and how values are shown.</summary>
public sealed class AuditLogServiceTests : IAsyncLifetime
{
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await _host.ReferenceSeeder.SeedAsync(_ct);
        await _host.Db.AuditLogs.ExecuteDeleteAsync(_ct); // start from an empty log: seeding writes entries too
        _host.User.Permissions.Clear();
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private AuditLogService Audit => _host.Scope.ServiceProvider.GetRequiredService<AuditLogService>();

    private async Task<long> LogAsync(string entity, string id, AuditAction action, string? oldValues, string? newValues, string user = "clerk", DateTime? at = null)
    {
        var log = new AuditLog
        {
            EntityName = entity, EntityId = id, Action = action, OldValues = oldValues, NewValues = newValues,
            UserId = user, UserName = user, CreatedAt = at ?? _host.Clock.UtcNow, IpAddress = "10.0.0.7", CorrelationId = "req-" + id,
        };
        _host.Db.AuditLogs.Add(log);
        await _host.Db.SaveChangesAsync(_ct);
        return log.Id;
    }

    [Fact]
    public void Business_records_are_an_allowlist_that_leaves_out_accounts_employees_and_settings()
    {
        var names = AuditLogService.BusinessEntityNames;
        Assert.Contains("Sale", names);
        Assert.Contains("PurchaseOrder", names);
        Assert.Contains("StockTransaction", names);
        Assert.Contains("Payment", names);
        Assert.Contains("Customer", names);
        Assert.Contains("Supplier", names);
        Assert.DoesNotContain("Employee", names);
        Assert.DoesNotContain("Setting", names);
        Assert.DoesNotContain("AuditLog", names);
        Assert.DoesNotContain("ApplicationUser", names);
    }

    [Fact]
    public async Task Managers_see_business_records_and_administrators_see_everything()
    {
        await LogAsync("Supplier", "1", AuditAction.Create, null, """{"SupplierName":"Dhaka Fabrics"}""");
        var userEntry = await LogAsync("ApplicationUser", "u-9", AuditAction.Update, """{"IsActive":true}""", """{"IsActive":false}""");
        await LogAsync("Setting", "3", AuditAction.Update, """{"Value":"10"}""", """{"Value":"15"}""");

        Assert.Empty((await Audit.ListAsync(new AuditLogQuery(), _ct)).Items);
        Assert.Null(await Audit.GetAsync(userEntry, _ct));
        Assert.Empty(await Audit.EntityNamesAsync(_ct));

        _host.User.Permissions.Add(Permissions.Administration.AuditViewBusiness);
        Assert.Equal(["Supplier"], (await Audit.ListAsync(new AuditLogQuery(), _ct)).Items.Select(r => r.EntityName));
        Assert.Equal(["Supplier"], await Audit.EntityNamesAsync(_ct));
        Assert.Null(await Audit.GetAsync(userEntry, _ct)); // an administrative entry behaves as missing
        Assert.Empty((await Audit.ListAsync(new AuditLogQuery(Entity: "ApplicationUser"), _ct)).Items);

        _host.User.Permissions.Add(Permissions.Administration.AuditViewAll);
        Assert.Equal(3, (await Audit.ListAsync(new AuditLogQuery(), _ct)).TotalCount);
        Assert.NotNull(await Audit.GetAsync(userEntry, _ct));
    }

    [Fact]
    public async Task Changes_made_through_services_are_listed_with_their_fields()
    {
        _host.User.Permissions.Add(Permissions.Parties.SuppliersManage);
        var supplier = (await _host.Suppliers.SaveAsync(null, new SupplierInput { Name = "Chattogram Knits", PaymentTermsDays = 15 }, _ct)).Value;
        _host.User.Permissions.Add(Permissions.Administration.AuditViewBusiness);

        var row = Assert.Single((await Audit.ListAsync(new AuditLogQuery(Entity: "Supplier", EntityId: supplier.ToString(System.Globalization.CultureInfo.InvariantCulture)), _ct)).Items);
        Assert.Equal((AuditAction.Create, "admin"), (row.Action, row.UserName));
        Assert.True(row.ChangedFields.Count is > 0 and <= 4);
        Assert.DoesNotContain("Id", row.ChangedFields);
        Assert.Equal(new DateTime(2026, 12, 11, 12, 0, 0), row.AtLocal); // 06:00 UTC is noon in Dhaka

        var details = (await Audit.GetAsync(row.Id, _ct))!;
        Assert.Contains(details.Changes, c => c is { Field: "SupplierName", OldValue: null, NewValue: "Chattogram Knits" });
    }

    [Fact]
    public async Task Details_pair_old_and_new_values_and_show_where_the_change_came_from()
    {
        _host.User.Permissions.Add(Permissions.Administration.AuditViewBusiness);
        var id = await LogAsync("Product", "7", AuditAction.Update, """{"Name":"Polo","IsActive":true}""", """{"Name":"Pique polo","IsActive":false}""");

        var details = (await Audit.GetAsync(id, _ct))!;

        Assert.Equal([new AuditChange("Name", "Polo", "Pique polo"), new AuditChange("IsActive", "true", "false")], details.Changes);
        Assert.Equal(("10.0.0.7", "req-7", "clerk"), (details.IpAddress, details.CorrelationId, details.UserName));
        Assert.Null(await Audit.GetAsync(999_999, _ct));
    }

    [Fact]
    public async Task The_list_filters_by_action_user_and_Dhaka_day()
    {
        _host.User.Permissions.Add(Permissions.Administration.AuditViewBusiness);
        await LogAsync("Sale", "1", AuditAction.Create, null, """{"InvoiceNumber":"INV-1"}""", "cashier1");
        await LogAsync("Sale", "1", AuditAction.Update, """{"Status":"Completed"}""", """{"Status":"Cancelled"}""", "manager");
        // 18:30 UTC on 9 Dec is 00:30 on 10 Dec in Dhaka.
        await LogAsync("Product", "2", AuditAction.SoftDelete, null, """{"IsDeleted":true}""", "manager", new DateTime(2026, 12, 9, 18, 30, 0, DateTimeKind.Utc));

        async Task<int> CountAsync(AuditLogQuery query) => (await Audit.ListAsync(query, _ct)).TotalCount;

        Assert.Equal(3, await CountAsync(new AuditLogQuery()));
        Assert.Equal(1, await CountAsync(new AuditLogQuery(Action: AuditAction.Update)));
        Assert.Equal(2, await CountAsync(new AuditLogQuery(User: "manag")));
        Assert.Equal(2, await CountAsync(new AuditLogQuery(Entity: "Sale", EntityId: "1")));
        Assert.Equal(1, await CountAsync(new AuditLogQuery(From: new DateOnly(2026, 12, 10), To: new DateOnly(2026, 12, 10))));
        Assert.Equal(0, await CountAsync(new AuditLogQuery(To: new DateOnly(2026, 12, 9))));
        Assert.Equal(2, await CountAsync(new AuditLogQuery(From: new DateOnly(2026, 12, 11))));

        var newest = (await Audit.ListAsync(new AuditLogQuery(), _ct)).Items[0];
        Assert.Equal((AuditAction.Update, "manager"), (newest.Action, newest.UserName)); // newest first; equal times by id
    }
}
