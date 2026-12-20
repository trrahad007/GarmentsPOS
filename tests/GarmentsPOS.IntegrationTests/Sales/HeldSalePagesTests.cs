using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.IntegrationTests.Sales;

/// <summary>Held sales at the POS (POS-08): hold, list, resume once, discard, and only your own.</summary>
public sealed class HeldSalePagesTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_cashier_holds_a_cart_and_resumes_it_with_todays_prices()
    {
        var data = new SalesTestData(factory, _ct);
        var item = await data.ItemAsync(price: 800m, stock: 4);
        var (cashier, _) = await data.CashierAsync(openRegister: true);
        var token = await data.PosTokenAsync(cashier);

        var empty = await data.PostAsync(cashier, "/Sales/Pos/hold", new { lines = Array.Empty<object>() }, token);
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);

        var held = await data.PostAsync(cashier, "/Sales/Pos/hold", new
        {
            lines = new[] { new { variantId = item.VariantId, quantity = 2, discount = new { kind = "amount", value = 50m } } },
            invoiceDiscount = new { kind = "percent", value = 5m },
            label = "Lady in blue",
        }, token);
        Assert.Equal(HttpStatusCode.OK, held.StatusCode);
        var id = (await held.Content.ReadFromJsonAsync<JsonElement>(_ct)).GetProperty("id").GetInt32();
        Assert.Equal(4, await factory.QueryAsync(db => db.StockBalances.Where(b => b.VariantId == item.VariantId).Select(b => b.QuantityOnHand).SingleAsync(_ct))); // nothing reserved

        var list = await cashier.GetFromJsonAsync<JsonElement>(new Uri("/Sales/Pos/held", UriKind.Relative), _ct);
        var row = Assert.Single(list.EnumerateArray());
        Assert.Equal(("Lady in blue", 2), (row.GetProperty("label").GetString(), row.GetProperty("items").GetInt32()));

        // Someone else's held sale behaves as missing.
        var (other, _) = await data.CashierAsync(openRegister: true);
        var otherToken = await data.PosTokenAsync(other);
        Assert.Equal(HttpStatusCode.NotFound, (await data.PostAsync(other, $"/Sales/Pos/held/{id}/resume", new { }, otherToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await data.PostAsync(other, $"/Sales/Pos/held/{id}/discard", new { }, otherToken)).StatusCode);

        // The price changed while it was on hold: resuming brings today's price.
        await factory.QueryAsync(async db =>
        {
            var variant = await db.ProductVariants.SingleAsync(v => v.Id == item.VariantId, _ct);
            variant.SellingPrice = 850m;
            await db.SaveChangesAsync(_ct);
            return 0;
        });
        var resumed = await data.PostAsync(cashier, $"/Sales/Pos/held/{id}/resume", new { }, token);
        Assert.Equal(HttpStatusCode.OK, resumed.StatusCode);
        var cart = await resumed.Content.ReadFromJsonAsync<JsonElement>(_ct);
        var line = Assert.Single(cart.GetProperty("lines").EnumerateArray());
        Assert.Equal((2, 850m, 50m, 4), (line.GetProperty("quantity").GetInt32(), line.GetProperty("price").GetDecimal(), line.GetProperty("lineDiscount").GetDecimal(), line.GetProperty("available").GetInt32()));
        Assert.Equal(5m, cart.GetProperty("invoiceDiscount").GetProperty("value").GetDecimal());

        // Resumed once: it's gone from the list.
        Assert.Equal(HttpStatusCode.NotFound, (await data.PostAsync(cashier, $"/Sales/Pos/held/{id}/resume", new { }, token)).StatusCode);
        Assert.Empty((await cashier.GetFromJsonAsync<JsonElement>(new Uri("/Sales/Pos/held", UriKind.Relative), _ct)).EnumerateArray());
    }

    [Fact]
    public async Task A_held_sale_can_be_discarded()
    {
        var data = new SalesTestData(factory, _ct);
        var item = await data.ItemAsync(price: 300m, stock: 2);
        var (cashier, _) = await data.CashierAsync(openRegister: true);
        var token = await data.PosTokenAsync(cashier);
        var held = await data.PostAsync(cashier, "/Sales/Pos/hold", new { lines = new[] { new { variantId = item.VariantId, quantity = 1 } } }, token);
        var id = (await held.Content.ReadFromJsonAsync<JsonElement>(_ct)).GetProperty("id").GetInt32();

        Assert.Equal(HttpStatusCode.NoContent, (await data.PostAsync(cashier, $"/Sales/Pos/held/{id}/discard", new { }, token)).StatusCode);
        Assert.False(await factory.QueryAsync(db => db.HeldSales.AnyAsync(h => h.Id == id, _ct)));
    }
}
