using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.People;
using GarmentsPOS.Infrastructure.Identity;
using GarmentsPOS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Infrastructure.Seeding;

/// <summary>
/// Demo staff, suppliers and one login per role for local development (docs/DATABASE_DESIGN.md §7).
/// Idempotent: every record is looked up by its natural key (code or user name) before it is created.
/// Business data is added as modules are built: demo catalog and opening stock (<see cref="DemoCatalogSeeder"/>).
/// </summary>
public sealed class DevelopmentDataSeeder(AppDbContext db, UserManager<ApplicationUser> users, DemoCatalogSeeder catalog)
{
    public static readonly IReadOnlyList<DemoAccount> Accounts =
    [
        new("admin", "Tanvir Ahmed", Roles.Admin, EmployeeCode: "EMP-0001"),
        new("manager", "Nusrat Jahan", Roles.Manager, EmployeeCode: "EMP-0002"),
        new("sales1", "Rahim Uddin", Roles.SalesEmployee, EmployeeCode: "EMP-0003"),
        new("sales2", "Farzana Akter", Roles.SalesEmployee, EmployeeCode: "EMP-0004"),
        new("inventory", "Kamal Hossain", Roles.InventoryOfficer, EmployeeCode: "EMP-0005"),
        new("supplier1", "Shahidul Islam", Roles.Supplier, SupplierCode: "SUP-0001"),
        new("supplier2", "Mahmuda Begum", Roles.Supplier, SupplierCode: "SUP-0002"),
    ];

    private static readonly Employee[] Employees =
    [
        Staff("EMP-0001", "Tanvir Ahmed", "System Administrator", "01711000001", new DateOnly(2024, 1, 7)),
        Staff("EMP-0002", "Nusrat Jahan", "Store Manager", "01711000002", new DateOnly(2024, 2, 1)),
        Staff("EMP-0003", "Rahim Uddin", "Sales Associate", "01711000003", new DateOnly(2024, 6, 15)),
        Staff("EMP-0004", "Farzana Akter", "Sales Associate", "01711000004", new DateOnly(2025, 3, 10)),
        Staff("EMP-0005", "Kamal Hossain", "Inventory Officer", "01711000005", new DateOnly(2024, 4, 20)),
    ];

    private static readonly Supplier[] Suppliers =
    [
        new()
        {
            SupplierCode = "SUP-0001", SupplierName = "Dhaka Fabrics Ltd.", CompanyName = "Dhaka Fabrics Ltd.",
            ContactPerson = "Shahidul Islam", Phone = "01819000001", Email = "orders@dhakafabrics.example",
            Address = "Plot 14, Tejgaon I/A, Dhaka 1208", PaymentTermsDays = 30,
        },
        new()
        {
            SupplierCode = "SUP-0002", SupplierName = "Chattogram Knitwear", CompanyName = "Chattogram Knitwear Pvt. Ltd.",
            ContactPerson = "Mahmuda Begum", Phone = "01819000002", Email = "sales@ctgknit.example",
            Address = "CEPZ Road, Halishahar, Chattogram 4216", PaymentTermsDays = 15,
        },
    ];

    public async Task SeedAsync(string password, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(password);

        foreach (var employee in Employees)
        {
            if (!await db.Employees.IgnoreQueryFilters().AnyAsync(e => e.EmployeeCode == employee.EmployeeCode, cancellationToken).ConfigureAwait(false))
            {
                db.Employees.Add(Copy(employee));
            }
        }

        foreach (var supplier in Suppliers)
        {
            if (!await db.Suppliers.IgnoreQueryFilters().AnyAsync(s => s.SupplierCode == supplier.SupplierCode, cancellationToken).ConfigureAwait(false))
            {
                db.Suppliers.Add(Copy(supplier));
            }
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        foreach (var account in Accounts)
        {
            await EnsureAccountAsync(account, password, cancellationToken).ConfigureAwait(false);
        }

        await catalog.SeedAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task EnsureAccountAsync(DemoAccount account, string password, CancellationToken cancellationToken)
    {
        if (await users.FindByNameAsync(account.UserName).ConfigureAwait(false) is not null)
        {
            return;
        }

        var user = new ApplicationUser
        {
            UserName = account.UserName,
            Email = $"{account.UserName}@garmentspos.local",
            EmailConfirmed = true,
            FullName = account.FullName,
            EmployeeId = account.EmployeeCode is null
                ? null
                : await db.Employees.Where(e => e.EmployeeCode == account.EmployeeCode).Select(e => (int?)e.Id).SingleAsync(cancellationToken).ConfigureAwait(false),
            SupplierId = account.SupplierCode is null
                ? null
                : await db.Suppliers.Where(s => s.SupplierCode == account.SupplierCode).Select(s => (int?)s.Id).SingleAsync(cancellationToken).ConfigureAwait(false),
        };

        Ensure(await users.CreateAsync(user, password).ConfigureAwait(false), account.UserName);
        Ensure(await users.AddToRoleAsync(user, account.Role).ConfigureAwait(false), account.UserName);
    }

    private static void Ensure(IdentityResult result, string userName)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"Could not seed demo account '{userName}': {string.Join("; ", result.Errors.Select(e => e.Description))}");
        }
    }

    private static Employee Staff(string code, string name, string designation, string phone, DateOnly joined) => new()
    {
        EmployeeCode = code,
        FullName = name,
        Designation = designation,
        Phone = phone,
        Email = $"{code.ToLowerInvariant()}@garmentspos.local",
        Address = "Dhaka",
        JoiningDate = joined,
    };

    private static Employee Copy(Employee e) => new()
    {
        EmployeeCode = e.EmployeeCode, FullName = e.FullName, Designation = e.Designation, Phone = e.Phone,
        Email = e.Email, Address = e.Address, JoiningDate = e.JoiningDate, EmploymentStatus = e.EmploymentStatus,
    };

    private static Supplier Copy(Supplier s) => new()
    {
        SupplierCode = s.SupplierCode, SupplierName = s.SupplierName, CompanyName = s.CompanyName,
        ContactPerson = s.ContactPerson, Phone = s.Phone, Email = s.Email, Address = s.Address,
        PaymentTermsDays = s.PaymentTermsDays,
    };

    public sealed record DemoAccount(string UserName, string FullName, string Role, string? EmployeeCode = null, string? SupplierCode = null);
}
