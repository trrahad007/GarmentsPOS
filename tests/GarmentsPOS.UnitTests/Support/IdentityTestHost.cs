using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Numbering;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Infrastructure.Numbering;
using GarmentsPOS.Infrastructure.Time;
using GarmentsPOS.Infrastructure.Identity;
using GarmentsPOS.Infrastructure.Persistence;
using GarmentsPOS.Infrastructure.Persistence.Interceptors;
using GarmentsPOS.Infrastructure.Seeding;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.UnitTests.Support;

/// <summary>
/// The production Identity configuration (<see cref="IdentitySetup"/>, <see cref="ApplicationSignInManager"/>,
/// EF stores, audit interceptor) wired to an in-memory SQLite <see cref="AppDbContext"/>.
/// </summary>
internal sealed class IdentityTestHost : IAsyncDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly ServiceProvider _root;

    public IdentityTestHost()
    {
        _connection.Open();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHttpContextAccessor();
        services.AddSingleton<IClock>(Clock);
        services.AddSingleton<ICurrentUser>(User);
        services.AddSingleton<IRequestContext>(new FakeRequestContext());
        services.AddScoped<AuditSaveChangesInterceptor>();
        services.AddDbContext<AppDbContext>((sp, o) => o
            .UseSqlite(_connection)
            .AddInterceptors(sp.GetRequiredService<AuditSaveChangesInterceptor>()));
        services.AddIdentity<ApplicationUser, ApplicationRole>(IdentitySetup.Configure)
            .AddEntityFrameworkStores<AppDbContext>()
            .AddSignInManager<ApplicationSignInManager>()
            .AddClaimsPrincipalFactory<ApplicationClaimsPrincipalFactory>()
            .AddDefaultTokenProviders();
        services.AddSingleton<IBusinessCalendar>(_ => new BusinessCalendar(Clock, BusinessCalendar.FindTimeZone(null)));
        services.AddScoped<IDocumentNumberGenerator, DocumentNumberGenerator>();
        services.AddScoped<RoleSeeder>();
        services.AddScoped<ReferenceDataSeeder>();
        services.AddScoped<IApplicationDbContext>(sp => sp.GetRequiredService<AppDbContext>());
        services.AddScoped<GarmentsPOS.Application.Features.Catalog.CatalogSetupService>();
        services.AddScoped<GarmentsPOS.Application.Features.Catalog.ProductService>();
        services.AddSingleton(Files);
        services.AddSingleton<GarmentsPOS.Application.Common.Files.IFileStorage>(Files);
        services.AddScoped<GarmentsPOS.Application.Features.Catalog.ProductImageService>();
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
        services.AddScoped<GarmentsPOS.Application.Features.Sales.PosQueryService>();
        services.AddScoped<GarmentsPOS.Application.Common.Interfaces.IManagerApproval, GarmentsPOS.Infrastructure.Identity.ManagerApproval>();
        services.AddScoped<GarmentsPOS.Application.Common.Interfaces.IUserDirectory, GarmentsPOS.Infrastructure.Identity.UserDirectory>();
        services.AddScoped<GarmentsPOS.Application.Features.Notifications.NotificationService>();
        services.AddScoped<GarmentsPOS.Application.Features.Notifications.NotificationInbox>();
        services.AddScoped<GarmentsPOS.Application.Features.SupplierPortal.SupplierPortalService>();
        services.AddScoped<GarmentsPOS.Application.Common.Settings.AppSettings>();
        services.AddScoped<DemoCatalogSeeder>();
        services.AddScoped<DevelopmentDataSeeder>();

        _root = services.BuildServiceProvider(validateScopes: true);
        Scope = _root.CreateAsyncScope();
        Db.Database.EnsureCreated();
    }

    public FakeClock Clock { get; } = new(new DateTime(2026, 12, 11, 6, 0, 0, DateTimeKind.Utc));

    public FakeCurrentUser User { get; } = new("admin-1", "admin");

    public AsyncServiceScope Scope { get; }

    public AppDbContext Db => Scope.ServiceProvider.GetRequiredService<AppDbContext>();

    public UserManager<ApplicationUser> Users => Scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

    public SignInManager<ApplicationUser> SignIn => Scope.ServiceProvider.GetRequiredService<SignInManager<ApplicationUser>>();

    public RoleManager<ApplicationRole> RoleManager => Scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();

    public IDocumentNumberGenerator Numbers => Scope.ServiceProvider.GetRequiredService<IDocumentNumberGenerator>();

    public DevelopmentDataSeeder DevelopmentSeeder => Scope.ServiceProvider.GetRequiredService<DevelopmentDataSeeder>();

    public ReferenceDataSeeder ReferenceSeeder => Scope.ServiceProvider.GetRequiredService<ReferenceDataSeeder>();

    public GarmentsPOS.Application.Features.Catalog.CatalogSetupService Catalog => Scope.ServiceProvider.GetRequiredService<GarmentsPOS.Application.Features.Catalog.CatalogSetupService>();

    public GarmentsPOS.Application.Features.Catalog.ProductService Products => Scope.ServiceProvider.GetRequiredService<GarmentsPOS.Application.Features.Catalog.ProductService>();

    public GarmentsPOS.Application.Features.Catalog.ProductImageService ProductImages => Scope.ServiceProvider.GetRequiredService<GarmentsPOS.Application.Features.Catalog.ProductImageService>();

    /// <summary>In-memory file storage behind <c>IFileStorage</c>.</summary>
    public InMemoryFileStorage Files { get; } = new();

    public GarmentsPOS.Application.Features.Inventory.StockService Stock => Scope.ServiceProvider.GetRequiredService<GarmentsPOS.Application.Features.Inventory.StockService>();

    public IBusinessCalendar Calendar => Scope.ServiceProvider.GetRequiredService<IBusinessCalendar>();

    public GarmentsPOS.Application.Features.People.SupplierService Suppliers => Scope.ServiceProvider.GetRequiredService<GarmentsPOS.Application.Features.People.SupplierService>();

    public RoleSeeder RoleSeeder => Scope.ServiceProvider.GetRequiredService<RoleSeeder>();

    /// <summary>A fresh scope (new DbContext), e.g. to read back what was saved.</summary>
    public AsyncServiceScope NewScope() => _root.CreateAsyncScope();

    public async ValueTask DisposeAsync()
    {
        await Scope.DisposeAsync();
        await _root.DisposeAsync();
        await _connection.DisposeAsync();
    }
}
