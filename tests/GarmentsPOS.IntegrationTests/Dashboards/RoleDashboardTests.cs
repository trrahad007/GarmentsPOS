using System.Net;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.People;
using GarmentsPOS.Domain.Purchasing;
using GarmentsPOS.IntegrationTests.Sales;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.IntegrationTests.Dashboards;

/// <summary>Sales (DSH-04) and inventory (DSH-05) dashboards show real figures.</summary>
public sealed class RoleDashboardTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_cashier_sees_their_sales_register_and_invoices()
    {
        var data = new SalesTestData(factory, _ct);
        var item = await data.ItemAsync(price: 650m, stock: 5);
        var (cashier, _) = await data.CashierAsync(openRegister: true);
        var (_, invoice) = await data.SellAsync(cashier, item.VariantId, 2, cash: 1300m);

        var page = WebUtility.HtmlDecode(await cashier.GetStringAsync(new Uri("/Sales/Dashboard", UriKind.Relative), _ct));

        Assert.Contains("৳1,300.00", page, StringComparison.Ordinal);
        Assert.Contains("is open", page, StringComparison.Ordinal);
        Assert.Contains(invoice, page, StringComparison.Ordinal);
        Assert.Contains("data-gp-chart", page, StringComparison.Ordinal);
        Assert.DoesNotContain(" style=\"", page, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task An_inventory_officer_sees_deliveries_to_receive()
    {
        var item = await new SalesTestData(factory, _ct).ItemAsync(price: 500m, stock: 1);
        var poNumber = $"PO-D-{Guid.NewGuid():N}"[..14];
        await factory.QueryAsync(async db =>
        {
            var supplier = new Supplier { SupplierCode = $"SUP-{poNumber[^4..]}", SupplierName = $"Supplier {poNumber}" };
            db.Suppliers.Add(supplier);
            await db.SaveChangesAsync(_ct);
            var order = new PurchaseOrder
            {
                PoNumber = poNumber, SupplierId = supplier.Id, WarehouseId = await db.Warehouses.Where(w => w.IsDefault).Select(w => w.Id).SingleAsync(_ct),
                OrderDate = new DateOnly(2026, 12, 1), ExpectedDeliveryDate = new DateOnly(2026, 12, 5), Status = PurchaseOrderStatus.Approved, ApprovedAt = DateTime.UtcNow,
            };
            order.Lines.Add(new PurchaseOrderLine { VariantId = item.VariantId, QuantityOrdered = 12, UnitCost = 200m });
            db.PurchaseOrders.Add(order);
            await db.SaveChangesAsync(_ct);
            return 0;
        });
        var userName = $"inv{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, Roles.InventoryOfficer);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.SignInAsync(userName, SqliteWebApplicationFactory.Password);

        var page = await client.GetStringAsync(new Uri("/Inventory/Dashboard", UriKind.Relative), _ct);

        Assert.Contains(poNumber, page, StringComparison.Ordinal);
        Assert.Contains("Late", page, StringComparison.Ordinal);
        Assert.Contains(">Receive<", page, StringComparison.Ordinal);
    }
}
