using GarmentsPOS.Application.Common.Numbering;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Administration;
using GarmentsPOS.Infrastructure.Identity;
using GarmentsPOS.Infrastructure.Persistence;
using GarmentsPOS.Infrastructure.Seeding;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.IntegrationTests.Database;

[Collection(SqlServerCollection.Name)]
public sealed class NumberingAndSeedingDatabaseTests(SqlServerFixture sqlServer)
{
    private const string SeedPassword = "GarmentsDev2026";
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Parallel_tills_never_receive_the_same_invoice_number()
    {
        await using var provider = SqlServerServices.Build(sqlServer.RequireConnectionString(), "numbering");
        await provider.InitializeDatabaseAsync(cancellationToken: _ct);

        var numbers = await Task.WhenAll(Enumerable.Range(0, 25).Select(async _ =>
        {
            await using var scope = provider.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<IDocumentNumberGenerator>().NextAsync(DocumentType.Invoice, _ct);
        }));

        Assert.Equal(25, numbers.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(
            Enumerable.Range(1, 25).Select(n => $"INV-2026-{n:D6}").Order(StringComparer.Ordinal),
            numbers.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_rolled_back_document_does_not_consume_its_number()
    {
        await using var provider = SqlServerServices.Build(sqlServer.RequireConnectionString(), "rollback");
        await provider.InitializeDatabaseAsync(cancellationToken: _ct);

        await using (var scope = provider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await using var transaction = await db.Database.BeginTransactionAsync(_ct);
            Assert.Equal("PO-2026-000001", await scope.ServiceProvider.GetRequiredService<IDocumentNumberGenerator>().NextAsync(DocumentType.PurchaseOrder, _ct));
            await transaction.RollbackAsync(_ct);
        }

        await using var next = provider.CreateAsyncScope();
        Assert.Equal("PO-2026-000001", await next.ServiceProvider.GetRequiredService<IDocumentNumberGenerator>().NextAsync(DocumentType.PurchaseOrder, _ct));
    }

    [Fact]
    public async Task Development_seed_creates_one_working_login_per_demo_account_and_is_idempotent()
    {
        await using var provider = SqlServerServices.Build(sqlServer.RequireConnectionString(), "seed");

        await provider.InitializeDatabaseAsync(SeedPassword, _ct);
        await provider.InitializeDatabaseAsync(SeedPassword, _ct);

        await using var scope = provider.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(DevelopmentDataSeeder.Accounts.Count, await db.Users.CountAsync(_ct));
        Assert.Equal(5, await db.Employees.CountAsync(_ct));
        Assert.Equal(2, await db.Suppliers.CountAsync(_ct));
        Assert.Equal(DemoCatalogSeeder.Products.Count, await db.Products.CountAsync(_ct));
        Assert.True(await db.StockTransactions.AnyAsync(_ct));
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<GarmentsPOS.Application.Features.Inventory.StockService>().FindMismatchesAsync(_ct));

        foreach (var account in DevelopmentDataSeeder.Accounts)
        {
            var user = await users.FindByNameAsync(account.UserName);
            Assert.NotNull(user);
            Assert.True(await users.CheckPasswordAsync(user, SeedPassword), account.UserName);
            Assert.True(await users.IsInRoleAsync(user, account.Role), account.UserName);
            Assert.Equal(account.Role == Roles.Supplier, user.SupplierId is not null);
            Assert.Equal(account.Role != Roles.Supplier, user.EmployeeId is not null);
        }
    }
}
