using GarmentsPOS.Application.Features.Catalog;
using GarmentsPOS.Application.Features.Dashboards;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.Application;

/// <summary>Registers Application-layer services. Feature services are added here as modules are built.</summary>
public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddScoped<DashboardService>();
        services.AddScoped<CatalogSetupService>();
        services.AddScoped<ProductService>();
        services.AddScoped<ProductImageService>();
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
        services.AddScoped<GarmentsPOS.Application.Features.Inventory.StockQueryService>();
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
        services.AddScoped<GarmentsPOS.Application.Features.Notifications.NotificationService>();
        services.AddScoped<GarmentsPOS.Application.Features.Notifications.NotificationInbox>();
        services.AddScoped<GarmentsPOS.Application.Features.SupplierPortal.SupplierPortalService>();
        services.AddScoped<GarmentsPOS.Application.Common.Settings.AppSettings>();
        return services;
    }
}
