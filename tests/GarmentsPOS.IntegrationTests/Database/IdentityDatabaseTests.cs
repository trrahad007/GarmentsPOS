using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.People;
using GarmentsPOS.Infrastructure.Identity;
using GarmentsPOS.Infrastructure.Persistence;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.IntegrationTests.Database;

/// <summary>Identity schema, constraints and seeding against SQL Server 2022.</summary>
[Collection(SqlServerCollection.Name)]
public sealed class IdentityDatabaseTests(SqlServerFixture sqlServer)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Initializer_migrates_and_seeds_roles_idempotently()
    {
        await using var provider = SqlServerServices.Build(sqlServer.RequireConnectionString(), "identity");

        await provider.InitializeDatabaseAsync(cancellationToken: _ct);
        await provider.InitializeDatabaseAsync(cancellationToken: _ct);

        await using var scope = provider.CreateAsyncScope();
        var roles = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Roles
            .Select(r => r.Name!).OrderBy(n => n).ToListAsync(_ct);
        Assert.Equal(Roles.All.Order(StringComparer.Ordinal), roles);
    }

    [Fact]
    public async Task SQL_Server_enforces_the_login_link_constraints()
    {
        await using var provider = SqlServerServices.Build(sqlServer.RequireConnectionString(), "identity");
        await provider.InitializeDatabaseAsync(cancellationToken: _ct);

        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        var employee = new Employee { EmployeeCode = "EMP-100", FullName = "Karim", Designation = "Cashier", JoiningDate = new DateOnly(2026, 1, 1) };
        var supplier = new Supplier { SupplierCode = "SUP-100", SupplierName = "Chittagong Knit" };
        db.AddRange(employee, supplier);
        await db.SaveChangesAsync(_ct);

        var both = new ApplicationUser { UserName = "both", Email = "both@shop.test", FullName = "Both", EmployeeId = employee.Id, SupplierId = supplier.Id };
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => users.CreateAsync(both, "Garments2026"));
        Assert.Contains("CK_AspNetUsers_EmployeeOrSupplier", error.InnerException?.Message, StringComparison.Ordinal);
    }
}
