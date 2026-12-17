using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.Domain.People;
using GarmentsPOS.Domain.Sales;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.IntegrationTests.Sales;

/// <summary>Shared set-up for sales page tests: an item with stock, a signed-in cashier with a register, script posts.</summary>
internal sealed partial class SalesTestData(SqliteWebApplicationFactory factory, CancellationToken ct)
{
    public async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, object body, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(path, UriKind.Relative)) { Content = JsonContent.Create(body) };
        request.Headers.Add("RequestVerificationToken", token);
        return await client.SendAsync(request, ct);
    }

    public Task<int> CashAsync() => factory.QueryAsync(db => db.PaymentMethods.Where(m => m.Code == "CASH").Select(m => m.Id).SingleAsync(ct));

    public async Task<(int VariantId, string Sku, string Style)> ItemAsync(decimal price, int stock)
    {
        var item = await factory.QueryAsync(async db =>
        {
            var style = "P" + Guid.NewGuid().ToString("N")[..7].ToUpperInvariant();
            var category = await db.Categories.FirstAsync(c => c.SizeGroup == SizeGroup.Alpha && c.IsActive, ct);
            var size = await db.Sizes.FirstAsync(s => s.Name == "M", ct);
            var color = await db.Colors.FirstAsync(c => c.Name == "Navy", ct);
            var product = new Product { Name = "POS tee " + style, StyleCode = style, CategoryId = category.Id };
            product.Variants.Add(new ProductVariant { SizeId = size.Id, ColorId = color.Id, Sku = style + "-NVY-M", SellingPrice = price });
            db.Products.Add(product);
            await db.SaveChangesAsync(ct);
            var main = await db.Warehouses.Where(w => w.IsDefault).Select(w => w.Id).SingleAsync(ct);
            return (product.Variants[0].Id, product.Variants[0].Sku, style, main);
        });

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GarmentsPOS.Infrastructure.Persistence.AppDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var moved = await scope.ServiceProvider.GetRequiredService<StockService>().IncreaseAsync(
            new StockMovement(item.Item1, item.main, stock, GarmentsPOS.Domain.Inventory.StockTransactionType.OpeningBalance,
                GarmentsPOS.Domain.Inventory.StockSourceType.OpeningBalance, UnitCost: 300m), ct);
        Assert.True(moved.IsSuccess);
        await transaction.CommitAsync(ct);
        return (item.Item1, item.Sku, item.style);
    }

    /// <summary>A signed-in salesperson with an employee record, optionally with a register already open.</summary>
    public async Task<(HttpClient Client, int EmployeeId)> CashierAsync(bool openRegister, string role = Roles.SalesEmployee)
    {
        var (employee, register) = await factory.QueryAsync(async db =>
        {
            var code = "E" + Guid.NewGuid().ToString("N")[..8];
            var e = new Employee { EmployeeCode = code, FullName = "Cashier " + code, Designation = "Sales" };
            db.Employees.Add(e);
            var main = await db.Warehouses.Where(w => w.IsDefault).Select(w => w.Id).SingleAsync(ct);
            var r = new CashRegister { Name = "Till " + code, WarehouseId = main };
            db.CashRegisters.Add(r);
            await db.SaveChangesAsync(ct);
            return (e.Id, r.Id);
        });
        var userName = $"csh{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, role, u => u.EmployeeId = employee);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Redirect, (await client.SignInAsync(userName, SqliteWebApplicationFactory.Password)).StatusCode);
        if (openRegister)
        {
            var opened = await client.SubmitAsync("/Sales/Register", "/Sales/Register/open", new Dictionary<string, string>
            {
                ["Open.RegisterId"] = register.ToString(CultureInfo.InvariantCulture), ["Open.OpeningFloat"] = "1000",
            });
            Assert.Equal("/Sales/Register", opened.Headers.Location?.OriginalString);
        }

        return (client, employee);
    }

    /// <summary>The antiforgery token the POS page hands its script.</summary>
    public async Task<string> PosTokenAsync(HttpClient client) =>
        WebUtility.HtmlDecode(TokenPattern().Match(await client.GetStringAsync(new Uri("/Sales/Pos", UriKind.Relative), ct)).Groups[1].Value);

    /// <summary>Sells through the POS endpoint (cash) and returns the sale id and invoice number.</summary>
    public async Task<(int SaleId, string InvoiceNumber)> SellAsync(HttpClient client, int variantId, int quantity, decimal cash, int? customerId = null)
    {
        var tenders = cash > 0 ? new[] { new { methodId = await CashAsync(), amount = cash } } : [];
        var cart = new { key = Guid.NewGuid(), lines = new[] { new { variantId, quantity } }, tenders, customerId };
        var response = await PostAsync(client, "/Sales/Pos/checkout", cart, await PosTokenAsync(client));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(ct);
        return (result.GetProperty("saleId").GetInt32(), result.GetProperty("invoiceNumber").GetString()!);
    }

    [GeneratedRegex("data-token=\"([^\"]+)\"")]
    private static partial Regex TokenPattern();
}
