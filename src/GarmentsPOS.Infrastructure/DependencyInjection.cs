using GarmentsPOS.Application.Common.Files;
using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Numbering;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Features.Accounts;
using GarmentsPOS.Application.Features.Dashboards;
using GarmentsPOS.Infrastructure.Dashboards;
using GarmentsPOS.Infrastructure.Files;
using GarmentsPOS.Infrastructure.Identity;
using GarmentsPOS.Infrastructure.Numbering;
using GarmentsPOS.Infrastructure.Persistence;
using GarmentsPOS.Infrastructure.Persistence.Interceptors;
using GarmentsPOS.Infrastructure.Seeding;
using GarmentsPOS.Infrastructure.Time;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.Infrastructure;

/// <summary>Registers Infrastructure services: time, persistence, ASP.NET Core Identity and seeders.</summary>
public static class DependencyInjection
{
    /// <summary>Name of the connection string in configuration (User Secrets in development).</summary>
    public const string ConnectionStringName = "Default";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IClock, SystemClock>();
        var timeZone = BusinessCalendar.FindTimeZone(configuration["Business:TimeZone"]);
        services.AddSingleton<IBusinessCalendar>(sp => new BusinessCalendar(sp.GetRequiredService<IClock>(), timeZone));

        services.Configure<FileStorageOptions>(configuration.GetSection(FileStorageOptions.SectionName));
        services.AddSingleton<IFileStorage, LocalFileStorage>();

        services.AddScoped<AuditSaveChangesInterceptor>();
        var connectionString = configuration.GetConnectionString(ConnectionStringName);
        services.AddDbContext<AppDbContext>((sp, options) =>
        {
            // Without a connection string the model is still available (e.g. for `dotnet ef migrations add`);
            // any database access then fails with a clear "connection string not initialized" error.
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                options.UseSqlServer();
            }
            else
            {
                options.UseSqlServer(connectionString);
            }

            options.AddInterceptors(sp.GetRequiredService<AuditSaveChangesInterceptor>());
        });
        services.AddScoped<IApplicationDbContext>(sp => sp.GetRequiredService<AppDbContext>());

        services.AddIdentity<ApplicationUser, ApplicationRole>(IdentitySetup.Configure)
            .AddEntityFrameworkStores<AppDbContext>()
            .AddSignInManager<ApplicationSignInManager>()
            .AddClaimsPrincipalFactory<ApplicationClaimsPrincipalFactory>()
            .AddDefaultTokenProviders();
        services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = IdentitySetup.SecurityStampValidationInterval);

        services.AddScoped<IAccountService, AccountService>();
        services.AddScoped<IAdminDashboardQueries, AdminDashboardQueries>();
        services.AddSingleton<GarmentsPOS.Application.Common.Exports.ISpreadsheetWriter, GarmentsPOS.Infrastructure.Exports.ClosedXmlSpreadsheetWriter>();
        services.AddScoped<GarmentsPOS.Application.Common.Interfaces.IUserNames, GarmentsPOS.Infrastructure.Identity.UserNames>();
        services.AddScoped<GarmentsPOS.Application.Common.Interfaces.IPortalAccounts, GarmentsPOS.Infrastructure.Identity.PortalAccounts>();
        services.AddScoped<GarmentsPOS.Application.Common.Interfaces.IStaffAccounts, GarmentsPOS.Infrastructure.Identity.StaffAccounts>();
        services.AddScoped<GarmentsPOS.Application.Features.Accounts.IUserAdministration, GarmentsPOS.Infrastructure.Identity.UserAdministration>();
        services.AddScoped<GarmentsPOS.Application.Common.Interfaces.IUserDirectory, GarmentsPOS.Infrastructure.Identity.UserDirectory>();
        services.AddScoped<GarmentsPOS.Application.Common.Interfaces.IManagerApproval, GarmentsPOS.Infrastructure.Identity.ManagerApproval>();
        services.AddScoped<IDocumentNumberGenerator, DocumentNumberGenerator>();
        services.AddScoped<GarmentsPOS.Application.Features.Inventory.IStockBalanceRows, GarmentsPOS.Infrastructure.Inventory.StockBalanceRows>();
        services.AddScoped<RoleSeeder>();
        services.AddScoped<ReferenceDataSeeder>();
        services.AddScoped<DemoCatalogSeeder>();
        services.AddScoped<DevelopmentDataSeeder>();

        return services;
    }
}
