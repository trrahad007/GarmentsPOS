using System.Net;
using GarmentsPOS.Application.Common.Validation;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.People;
using GarmentsPOS.IntegrationTests.Sales;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;

namespace GarmentsPOS.IntegrationTests.Hardening;

/// <summary>
/// QA-04: list pages and reports run the same number of SQL commands whatever the number of rows — no query per row
/// (N+1). Each page is measured with a few rows and again with several times as many. Own database per class.
/// </summary>
public sealed class QueryCountTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private static readonly string[] Pages =
    [
        "/Sales/Invoices", "/Inventory/Stock", "/Inventory/Stock/Movements", "/Catalog/Products", "/People/Customers", "/People/Suppliers",
        "/Administration/Audit", "/Admin/Users", "/Reports/Sales?preset=Today", "/Reports/Inventory?preset=Today",
        "/Reports/Employees?preset=Today", "/Reports/ProfitAndLoss?preset=Today", "/Admin/Dashboard",
    ];

    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private async Task AddRowsAsync(int count)
    {
        var data = new SalesTestData(factory, _ct);
        var (cashier, _) = await data.CashierAsync(openRegister: true);
        for (var i = 0; i < count; i++)
        {
            var item = await data.ItemAsync(price: 300m + i, stock: 5);
            await data.SellAsync(cashier, item.VariantId, 1, cash: 300m + i);
        }

        await factory.QueryAsync(async db =>
        {
            for (var i = 0; i < count; i++)
            {
                var tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
                var phone = "017" + Random.Shared.Next(10_000_000, 99_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);
                db.Customers.Add(new Customer { CustomerCode = $"CUS-{tag}", FullName = $"Customer {tag}", Phone = phone, PhoneKey = ContactFormat.PhoneKey(phone) });
                db.Suppliers.Add(new Supplier { SupplierCode = $"SUP-{tag}", SupplierName = $"Supplier {tag}" });
            }

            return await db.SaveChangesAsync(_ct);
        });
    }

    private async Task<Dictionary<string, int>> MeasureAsync(HttpClient client, SqlCommandCounter counter)
    {
        var counts = new Dictionary<string, int>();
        foreach (var page in Pages)
        {
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(new Uri(page, UriKind.Relative), _ct)).StatusCode); // warm-up
            counter.Reset();
            var response = await client.GetAsync(new Uri(page, UriKind.Relative), _ct);
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{page}: {(int)response.StatusCode}");
            counts[page] = counter.Count;
        }

        return counts;
    }

    [Fact]
    public async Task List_pages_and_reports_do_not_query_once_per_row()
    {
        var userName = $"qc{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, Roles.Admin);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Redirect, (await client.SignInAsync(userName, SqliteWebApplicationFactory.Password)).StatusCode);
        using var counter = new SqlCommandCounter(factory.Connection);

        await AddRowsAsync(2);
        var few = await MeasureAsync(client, counter);
        await AddRowsAsync(6);
        var many = await MeasureAsync(client, counter);

        Assert.All(few, p => Assert.True(p.Value > 0, $"{p.Key}: no SQL commands counted, so the counter isn't seeing this app."));
        var growing = Pages.Where(p => many[p] != few[p]).Select(p => $"{p}: {few[p]} commands with 2 sales, {many[p]} with 8").ToList();
        Assert.True(growing.Count == 0, "Query count grows with the data:\n" + string.Join('\n', growing));
    }
}
