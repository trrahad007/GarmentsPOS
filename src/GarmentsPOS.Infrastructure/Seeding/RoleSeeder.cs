using GarmentsPOS.Application.Security;
using GarmentsPOS.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;

namespace GarmentsPOS.Infrastructure.Seeding;

/// <summary>Creates the five application roles if they are missing. Safe to run on every start.</summary>
public sealed class RoleSeeder(RoleManager<ApplicationRole> roleManager)
{
    private static readonly Dictionary<string, string> Descriptions = new()
    {
        [Roles.Admin] = "System administration: users, employees, catalog configuration, settings and audit.",
        [Roles.Manager] = "Runs the business: approvals, purchasing, finance and reports.",
        [Roles.SalesEmployee] = "Counter sales: cash register, POS, invoices and returns.",
        [Roles.InventoryOfficer] = "Goods receiving, inspection, stock and rejections.",
        [Roles.Supplier] = "External supplier portal: own purchase orders, deliveries and payments.",
    };

    public async Task SeedAsync()
    {
        foreach (var role in Roles.All)
        {
            if (await roleManager.RoleExistsAsync(role).ConfigureAwait(false))
            {
                continue;
            }

            var result = await roleManager.CreateAsync(new ApplicationRole(role) { Description = Descriptions[role] }).ConfigureAwait(false);
            if (!result.Succeeded)
            {
                throw new InvalidOperationException(
                    $"Could not create role '{role}': {string.Join("; ", result.Errors.Select(e => e.Description))}");
            }
        }
    }
}
