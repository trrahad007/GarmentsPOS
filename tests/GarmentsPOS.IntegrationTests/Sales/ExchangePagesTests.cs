using System.Net;
using System.Text.RegularExpressions;
using GarmentsPOS.Domain.Finance;
using GarmentsPOS.Domain.Sales;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.IntegrationTests.Sales;

/// <summary>Exchanges (RET-03): return and new sale in one step, the refund paying as exchange credit.</summary>
public sealed partial class ExchangePagesTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_shirt_is_swapped_for_a_dearer_one_and_the_customer_pays_the_difference()
    {
        var data = new SalesTestData(factory, _ct);
        var small = await data.ItemAsync(price: 500m, stock: 3);
        var large = await data.ItemAsync(price: 650m, stock: 3);
        var (cashier, _) = await data.CashierAsync(openRegister: true);
        var (saleId, _) = await data.SellAsync(cashier, small.VariantId, 1, cash: 500m);
        var saleLine = await factory.QueryAsync(db => db.SaleLines.Where(l => l.SaleId == saleId).Select(l => l.Id).SingleAsync(_ct));
        var form = $"/Sales/Exchanges/new?sale={saleId}";
        var page = await cashier.GetStringAsync(new Uri(form, UriKind.Relative), _ct);
        Assert.DoesNotContain(" style=\"", page, StringComparison.OrdinalIgnoreCase);
        var key = KeyPattern().Match(page).Groups[1].Value;
        var cash = await data.CashAsync();
        Dictionary<string, string> Fields(string step, string code, string amount) => new()
        {
            ["Exchange.Key"] = key, ["Exchange.Lines[0].SaleLineId"] = $"{saleLine}", ["Exchange.Lines[0].Quantity"] = "1",
            ["Exchange.Lines[0].Condition"] = "Resellable", ["Exchange.Reason"] = "Too small",
            ["Exchange.Items[0].Code"] = code, ["Exchange.Items[0].Quantity"] = "1",
            ["Exchange.PaymentMethodId"] = $"{cash}", ["Exchange.Amount"] = amount, ["step"] = step,
        };

        // Swapping for something cheaper is a return, not an exchange.
        var cheaper = await data.ItemAsync(price: 300m, stock: 2);
        var refused = await cashier.SubmitAsync(form, form, Fields("quote", cheaper.Sku, "0"));
        Assert.Contains("cost less than the refund", WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync(_ct)), StringComparison.Ordinal);

        var quote = WebUtility.HtmlDecode(await (await cashier.SubmitAsync(form, form, Fields("quote", large.Sku, ""))).Content.ReadAsStringAsync(_ct));
        Assert.Contains("৳150.00", quote, StringComparison.Ordinal); // 650 − 500

        var done = await cashier.SubmitAsync(form, form, Fields("complete", large.Sku, "200"));
        Assert.Equal(HttpStatusCode.Redirect, done.StatusCode);
        Assert.Matches("^/Sales/Invoices/[0-9]+$", done.Headers.Location!.OriginalString);

        var result = await factory.QueryAsync(async db =>
        {
            var r = await db.SalesReturns.AsNoTracking().SingleAsync(x => x.SaleId == saleId, _ct);
            var sale = await db.Sales.AsNoTracking().SingleAsync(x => x.Id == r.ExchangeSaleId, _ct);
            var methods = await db.Payments.AsNoTracking().Where(p => p.Allocations.Any(a => a.SaleId == sale.Id || a.SalesReturnId == r.Id))
                .Select(p => new { p.Direction, Method = p.PaymentMethod!.Code, p.Amount }).ToListAsync(_ct);
            return (r.Status, r.MoneyRefund, sale.GrandTotal, sale.PaidAmount, sale.ChangeGiven, methods);
        });
        Assert.Equal((SalesReturnStatus.Completed, 500m, 650m, 650m, 50m), (result.Status, result.MoneyRefund, result.GrandTotal, result.PaidAmount, result.ChangeGiven));
        Assert.Contains(result.methods, p => p.Direction == PaymentDirection.Outbound && p.Method == "EXCHANGE" && p.Amount == 500m);
        Assert.Contains(result.methods, p => p.Direction == PaymentDirection.Inbound && p.Method == "EXCHANGE" && p.Amount == 500m);
        Assert.Contains(result.methods, p => p.Direction == PaymentDirection.Inbound && p.Method == "CASH" && p.Amount == 150m);
        Assert.Equal(3, await factory.QueryAsync(db => db.StockBalances.Where(b => b.VariantId == small.VariantId).Select(b => b.QuantityOnHand).SingleAsync(_ct)));
        Assert.Equal(2, await factory.QueryAsync(db => db.StockBalances.Where(b => b.VariantId == large.VariantId).Select(b => b.QuantityOnHand).SingleAsync(_ct)));
    }

    [Fact]
    public async Task Exchange_credit_never_appears_on_forms_and_cannot_be_used_directly()
    {
        var data = new SalesTestData(factory, _ct);
        var item = await data.ItemAsync(price: 400m, stock: 2);
        var (cashier, _) = await data.CashierAsync(openRegister: true);
        Assert.DoesNotContain("Exchange credit", await cashier.GetStringAsync(new Uri("/Sales/Pos", UriKind.Relative), _ct), StringComparison.Ordinal);

        var credit = await factory.QueryAsync(db => db.PaymentMethods.Where(m => m.Code == "EXCHANGE").Select(m => m.Id).SingleAsync(_ct));
        var cart = new { key = Guid.NewGuid(), lines = new[] { new { variantId = item.VariantId, quantity = 1 } }, tenders = new[] { new { methodId = credit, amount = 400m } } };
        var response = await data.PostAsync(cashier, "/Sales/Pos/checkout", cart, await data.PosTokenAsync(cashier));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, await factory.QueryAsync(db => db.Sales.CountAsync(s => s.Lines.Any(l => l.VariantId == item.VariantId), _ct)));
    }

    [GeneratedRegex("name=\"Exchange.Key\" value=\"([^\"]+)\"")]
    private static partial Regex KeyPattern();
}
