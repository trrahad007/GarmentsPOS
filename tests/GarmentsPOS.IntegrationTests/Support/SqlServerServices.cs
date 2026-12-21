using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Numbering;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Infrastructure.Identity;
using GarmentsPOS.Infrastructure.Numbering;
using GarmentsPOS.Infrastructure.Persistence;
using GarmentsPOS.Infrastructure.Persistence.Interceptors;
using GarmentsPOS.Infrastructure.Seeding;
using GarmentsPOS.Infrastructure.Time;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.IntegrationTests.Support;

/// <summary>The production Infrastructure services wired to a fresh, uniquely named SQL Server database.</summary>
internal static class SqlServerServices
{
    public static readonly DateTime Now = new(2026, 12, 11, 7, 0, 0, DateTimeKind.Utc);

    /// <param name="currentUser">Who the services act as; the anonymous seeder by default.</param>
    public static ServiceProvider Build(string serverConnectionString, string databasePrefix, ICurrentUser? currentUser = null)
    {
        var connectionString = new SqlConnectionStringBuilder(serverConnectionString)
        {
            InitialCatalog = $"GarmentsPOS_{databasePrefix}_{Guid.NewGuid():N}",
        }.ConnectionString;

        var clock = new FixedClock(Now);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHttpContextAccessor();
        services.AddSingleton<IClock>(clock);
        services.AddSingleton<IBusinessCalendar>(new BusinessCalendar(clock, BusinessCalendar.FindTimeZone(null)));
        services.AddSingleton<ICurrentUser>(currentUser ?? new SystemUser(userName: "seeder"));
        services.AddSingleton<IRequestContext>(new NoRequest());
        services.AddScoped<AuditSaveChangesInterceptor>();
        services.AddDbContext<AppDbContext>((sp, o) => o
            .UseSqlServer(connectionString)
            .AddInterceptors(sp.GetRequiredService<AuditSaveChangesInterceptor>()));
        services.AddIdentity<ApplicationUser, ApplicationRole>(IdentitySetup.Configure)
            .AddEntityFrameworkStores<AppDbContext>()
            .AddSignInManager<ApplicationSignInManager>()
            .AddClaimsPrincipalFactory<ApplicationClaimsPrincipalFactory>()
            .AddDefaultTokenProviders();
        services.AddScoped<IDocumentNumberGenerator, DocumentNumberGenerator>();
        services.AddScoped<RoleSeeder>();
        services.AddScoped<ReferenceDataSeeder>();
        services.AddScoped<DemoCatalogSeeder>();
        services.AddScoped<DevelopmentDataSeeder>();
        services.AddScoped<GarmentsPOS.Application.Common.Interfaces.IApplicationDbContext>(sp => sp.GetRequiredService<AppDbContext>());
        services.AddScoped<GarmentsPOS.Application.Features.Inventory.IStockBalanceRows, GarmentsPOS.Infrastructure.Inventory.StockBalanceRows>();
        services.AddScoped<GarmentsPOS.Application.Features.Inventory.StockService>();
        services.AddScoped<GarmentsPOS.Application.Features.Inventory.OpeningStockService>();
        services.AddScoped<GarmentsPOS.Application.Features.Inventory.RejectionService>();
        services.AddScoped<GarmentsPOS.Application.Features.Purchasing.PurchaseReturnService>();
        services.AddScoped<GarmentsPOS.Application.Features.Finance.ExpenseService>();
        services.AddScoped<GarmentsPOS.Application.Features.Inventory.StockAdjustmentService>();
        services.AddScoped<GarmentsPOS.Application.Features.Inventory.StockTransferService>();
        services.AddScoped<GarmentsPOS.Application.Features.Reports.ProfitAndLossService>();
        services.AddScoped<GarmentsPOS.Application.Features.Reports.SalesSummaryService>();
        services.AddScoped<GarmentsPOS.Application.Features.Sales.HeldSaleService>();
        services.AddScoped<GarmentsPOS.Application.Features.Sales.ExchangeService>();
        services.AddScoped<GarmentsPOS.Application.Features.SupplierPortal.SupplierFinanceService>();
        services.AddScoped<GarmentsPOS.Application.Features.Administration.AuditLogService>();
        services.AddScoped<GarmentsPOS.Application.Features.People.EmployeeService>();
        services.AddScoped<GarmentsPOS.Application.Features.Administration.SettingsService>();
        services.AddScoped<GarmentsPOS.Application.Features.Administration.HealthCheckService>();
        services.AddScoped<GarmentsPOS.Application.Features.Administration.TillSetupService>();
        services.AddScoped<GarmentsPOS.Application.Features.Reports.PurchasingReportService>();
        services.AddScoped<GarmentsPOS.Application.Features.Reports.InventoryReportService>();
        services.AddScoped<GarmentsPOS.Application.Features.Reports.EmployeeSalesReportService>();
        services.AddScoped<GarmentsPOS.Application.Common.Interfaces.IUserNames, GarmentsPOS.Infrastructure.Identity.UserNames>();
        services.AddScoped<GarmentsPOS.Application.Features.Inventory.StockQueryService>();
        services.AddScoped<GarmentsPOS.Application.Common.Interfaces.IPortalAccounts, GarmentsPOS.Infrastructure.Identity.PortalAccounts>();
        services.AddScoped<GarmentsPOS.Application.Common.Interfaces.IStaffAccounts, GarmentsPOS.Infrastructure.Identity.StaffAccounts>();
        services.AddScoped<GarmentsPOS.Application.Features.Accounts.IUserAdministration, GarmentsPOS.Infrastructure.Identity.UserAdministration>();
        services.AddScoped<GarmentsPOS.Application.Features.People.SupplierService>();
        services.AddScoped<GarmentsPOS.Application.Features.Purchasing.PurchaseOrderService>();
        services.AddScoped<GarmentsPOS.Application.Features.Purchasing.GoodsReceiptService>();
        services.AddScoped<GarmentsPOS.Application.Features.Sales.CashRegisterService>();
        services.AddScoped<GarmentsPOS.Application.Features.Sales.SaleQueryService>();
        services.AddScoped<GarmentsPOS.Application.Features.Sales.SaleCancellationService>();
        services.AddScoped<GarmentsPOS.Application.Features.Sales.SalesReturnService>();
        services.AddScoped<GarmentsPOS.Application.Features.People.CustomerService>();
        services.AddScoped<GarmentsPOS.Application.Features.Finance.PaymentService>();
        services.AddScoped<GarmentsPOS.Application.Features.Finance.CustomerAccountService>();
        services.AddScoped<GarmentsPOS.Application.Features.Finance.SupplierAccountService>();
        services.AddScoped<GarmentsPOS.Application.Features.Sales.CheckoutService>();
        services.AddScoped<GarmentsPOS.Application.Common.Interfaces.IManagerApproval, GarmentsPOS.Infrastructure.Identity.ManagerApproval>();
        services.AddScoped<GarmentsPOS.Application.Common.Interfaces.IUserDirectory, GarmentsPOS.Infrastructure.Identity.UserDirectory>();
        services.AddScoped<GarmentsPOS.Application.Features.Notifications.NotificationService>();
        services.AddScoped<GarmentsPOS.Application.Common.Settings.AppSettings>();
        return services.BuildServiceProvider();
    }
}
