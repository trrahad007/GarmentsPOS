using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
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

/// <summary>The POS screen and its endpoints (POS-03/04) through HTTP: access, antiforgery, server prices, checkout.</summary>
public sealed partial class PosPageTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Without_an_open_register_the_POS_asks_you_to_open_one()
    {
        var (client, _) = await CashierAsync(openRegister: false);
        using (client)
        {
            var page = await client.GetStringAsync(new Uri("/Sales/Pos", UriKind.Relative), _ct);

            Assert.Contains("Open a register to start selling", page, StringComparison.Ordinal);
            Assert.Contains("href=\"/Sales/Register\"", page, StringComparison.Ordinal);
            Assert.DoesNotContain("data-gp-pos", page, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_cashier_finds_scans_and_sells_at_the_catalogue_price()
    {
        var item = await ItemAsync(price: 650m, stock: 5);
        var (client, _) = await CashierAsync(openRegister: true);
        using (client)
        {
            var page = await client.GetStringAsync(new Uri("/Sales/Pos", UriKind.Relative), _ct);
            Assert.DoesNotContain(" style=\"", page, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotMatch("<script(?![^>]*\\ssrc=)", page);
            var token = WebUtility.HtmlDecode(TokenPattern().Match(page).Groups[1].Value);

            var products = await client.GetStringAsync(new Uri($"/Sales/Pos/products?q={item.Style}", UriKind.Relative), _ct);
            using (var doc = JsonDocument.Parse(products))
            {
                var variant = doc.RootElement[0].GetProperty("variants")[0];
                Assert.Equal((item.VariantId, 650m, 5), (variant.GetProperty("id").GetInt32(), variant.GetProperty("price").GetDecimal(), variant.GetProperty("available").GetInt32()));
            }

            var scan = await client.GetStringAsync(new Uri($"/Sales/Pos/scan?code={item.Sku}", UriKind.Relative), _ct);
            Assert.Contains($"\"id\":{item.VariantId}", scan, StringComparison.Ordinal);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/Sales/Pos/scan?code=NOPE-0000", UriKind.Relative), _ct)).StatusCode);

            // The script's cart carries no price; an extra "unitPrice" field is simply ignored.
            var cart = new
            {
                key = Guid.NewGuid(),
                lines = new[] { new { variantId = item.VariantId, quantity = 2, unitPrice = 1m } },
                tenders = new[] { new { methodId = await CashAsync(), amount = 1500m } },
            };
            var preview = await PostAsync(client, "/Sales/Pos/preview", cart, token);
            Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
            Assert.Equal(1300m, (await preview.Content.ReadFromJsonAsync<JsonElement>(_ct)).GetProperty("sale").GetProperty("grandTotal").GetDecimal());

            var checkout = await PostAsync(client, "/Sales/Pos/checkout", cart, token);
            Assert.Equal(HttpStatusCode.OK, checkout.StatusCode);
            var result = await checkout.Content.ReadFromJsonAsync<JsonElement>(_ct);
            Assert.Equal((1300m, 200m), (result.GetProperty("grandTotal").GetDecimal(), result.GetProperty("change").GetDecimal()));
            Assert.StartsWith("INV-", result.GetProperty("invoiceNumber").GetString(), StringComparison.Ordinal);
            Assert.Equal(3, await factory.QueryAsync(db => db.StockBalances.Where(b => b.VariantId == item.VariantId).Select(b => b.QuantityOnHand).SingleAsync(_ct)));

            // Submitting the same cart again (a double click) doesn't sell twice.
            var again = await PostAsync(client, "/Sales/Pos/checkout", cart, token);
            Assert.True((await again.Content.ReadFromJsonAsync<JsonElement>(_ct)).GetProperty("wasRepeat").GetBoolean());
            Assert.Equal(3, await factory.QueryAsync(db => db.StockBalances.Where(b => b.VariantId == item.VariantId).Select(b => b.QuantityOnHand).SingleAsync(_ct)));
        }
    }

    [Fact]
    public async Task A_script_post_without_the_antiforgery_token_is_refused()
    {
        var item = await ItemAsync(price: 100m, stock: 5);
        var (client, _) = await CashierAsync(openRegister: true);
        using (client)
        {
            var cart = new { key = Guid.NewGuid(), lines = new[] { new { variantId = item.VariantId, quantity = 1 } }, tenders = new[] { new { methodId = await CashAsync(), amount = 100m } } };

            var response = await client.PostAsJsonAsync(new Uri("/Sales/Pos/checkout", UriKind.Relative), cart, _ct);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(5, await factory.QueryAsync(db => db.StockBalances.Where(b => b.VariantId == item.VariantId).Select(b => b.QuantityOnHand).SingleAsync(_ct)));
        }
    }

    [Fact]
    public async Task Checkout_problems_come_back_as_messages()
    {
        var item = await ItemAsync(price: 100m, stock: 1);
        var (client, _) = await CashierAsync(openRegister: true);
        using (client)
        {
            var token = WebUtility.HtmlDecode(TokenPattern().Match(await client.GetStringAsync(new Uri("/Sales/Pos", UriKind.Relative), _ct)).Groups[1].Value);
            var cart = new { key = Guid.NewGuid(), lines = new[] { new { variantId = item.VariantId, quantity = 3 } }, tenders = new[] { new { methodId = await CashAsync(), amount = 300m } } };

            var response = await PostAsync(client, "/Sales/Pos/checkout", cart, token);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>(_ct);
            Assert.Equal("sale.insufficient_stock", body.GetProperty("code").GetString());
        }
    }

    [Theory]
    [InlineData(Roles.InventoryOfficer)]
    [InlineData(Roles.Admin)]
    public async Task Staff_who_do_not_sell_cannot_reach_the_POS(string role)
    {
        var userName = $"pos{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, role);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.SignInAsync(userName, SqliteWebApplicationFactory.Password);

        foreach (var path in new[] { "/Sales/Pos", "/Sales/Pos/products" })
        {
            var response = await client.GetAsync(new Uri(path, UriKind.Relative), _ct);
            Assert.StartsWith("http://localhost/Account/AccessDenied", response.Headers.Location?.ToString(), StringComparison.Ordinal);
        }
    }

    private async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, object body, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(path, UriKind.Relative)) { Content = JsonContent.Create(body) };
        request.Headers.Add("RequestVerificationToken", token);
        return await client.SendAsync(request, _ct);
    }

    private Task<int> CashAsync() => factory.QueryAsync(db => db.PaymentMethods.Where(m => m.Code == "CASH").Select(m => m.Id).SingleAsync(_ct));

    private async Task<(int VariantId, string Sku, string Style)> ItemAsync(decimal price, int stock)
    {
        var item = await factory.QueryAsync(async db =>
        {
            var style = "P" + Guid.NewGuid().ToString("N")[..7].ToUpperInvariant();
            var category = await db.Categories.FirstAsync(c => c.SizeGroup == SizeGroup.Alpha && c.IsActive, _ct);
            var size = await db.Sizes.FirstAsync(s => s.Name == "M", _ct);
            var color = await db.Colors.FirstAsync(c => c.Name == "Navy", _ct);
            var product = new Product { Name = "POS tee " + style, StyleCode = style, CategoryId = category.Id };
            product.Variants.Add(new ProductVariant { SizeId = size.Id, ColorId = color.Id, Sku = style + "-NVY-M", SellingPrice = price });
            db.Products.Add(product);
            await db.SaveChangesAsync(_ct);
            var main = await db.Warehouses.Where(w => w.IsDefault).Select(w => w.Id).SingleAsync(_ct);
            return (product.Variants[0].Id, product.Variants[0].Sku, style, main);
        });

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GarmentsPOS.Infrastructure.Persistence.AppDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(_ct);
        var moved = await scope.ServiceProvider.GetRequiredService<StockService>().IncreaseAsync(
            new StockMovement(item.Item1, item.main, stock, GarmentsPOS.Domain.Inventory.StockTransactionType.OpeningBalance,
                GarmentsPOS.Domain.Inventory.StockSourceType.OpeningBalance, UnitCost: 300m), _ct);
        Assert.True(moved.IsSuccess);
        await transaction.CommitAsync(_ct);
        return (item.Item1, item.Sku, item.style);
    }

    /// <summary>A signed-in salesperson with an employee record, optionally with a register already open.</summary>
    private async Task<(HttpClient Client, int EmployeeId)> CashierAsync(bool openRegister)
    {
        var (employee, register) = await factory.QueryAsync(async db =>
        {
            var code = "E" + Guid.NewGuid().ToString("N")[..8];
            var e = new Employee { EmployeeCode = code, FullName = "Cashier " + code, Designation = "Sales" };
            db.Employees.Add(e);
            var main = await db.Warehouses.Where(w => w.IsDefault).Select(w => w.Id).SingleAsync(_ct);
            var r = new CashRegister { Name = "Till " + code, WarehouseId = main };
            db.CashRegisters.Add(r);
            await db.SaveChangesAsync(_ct);
            return (e.Id, r.Id);
        });
        var userName = $"csh{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, Roles.SalesEmployee, u => u.EmployeeId = employee);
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

    [GeneratedRegex("data-token=\"([^\"]+)\"")]
    private static partial Regex TokenPattern();
}
