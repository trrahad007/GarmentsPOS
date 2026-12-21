using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GarmentsPOS.Application.Security;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.IntegrationTests.Sales;

/// <summary>
/// The redesigned till: full-screen layout with the theme switch, item-group pills and filters fed by real data,
/// the photo id on scans, and adding a customer from the till (only with <c>customers.manage</c>).
/// </summary>
public sealed class PosRedesignTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private SalesTestData Data => new(factory, _ct);

    [Fact]
    public async Task The_till_is_full_screen_with_the_scanner_theme_switch_and_item_group_pills()
    {
        await Data.ItemAsync(price: 500m, stock: 3);
        var (client, _) = await Data.CashierAsync(openRegister: true);
        using (client)
        {
            var page = await client.GetStringAsync(new Uri("/Sales/Pos", UriKind.Relative), _ct);

            Assert.Contains("class=\"gp-till\"", page, StringComparison.Ordinal);
            Assert.DoesNotContain("gp-sidebar__label", page, StringComparison.Ordinal); // no back-office sidebar
            Assert.Contains("data-gp-pos-scan", page, StringComparison.Ordinal);
            Assert.Contains("data-gp-theme-toggle", page, StringComparison.Ordinal);
            Assert.Contains("/js/theme.js", page, StringComparison.Ordinal);
            var group = await factory.QueryAsync(db => db.ItemGroups.Where(g => g.Name == "Menswear").Select(g => g.Id).SingleAsync(_ct));
            Assert.Contains($"data-group=\"{group}\">Menswear</button>", page, StringComparison.Ordinal);
            Assert.DoesNotContain(">Womenswear</button>", page, StringComparison.Ordinal); // nothing to sell there in this test
            Assert.DoesNotContain(" style=\"", page, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotMatch("<script(?![^>]*\\ssrc=)", page);
        }
    }

    [Fact]
    public async Task Products_can_be_narrowed_to_an_item_group_and_to_what_is_in_stock()
    {
        var inStock = await Data.ItemAsync(price: 500m, stock: 2);
        var soldOut = await factory.QueryAsync(async db =>
        {
            // A product that never had stock in this shop (the helper only makes items with stock).
            var style = "P" + Guid.NewGuid().ToString("N")[..7].ToUpperInvariant();
            var category = await db.Categories.FirstAsync(c => c.SizeGroup == Domain.Catalog.SizeGroup.Alpha && c.IsActive, _ct);
            var size = await db.Sizes.FirstAsync(x => x.Name == "M", _ct);
            var color = await db.Colors.FirstAsync(c => c.Name == "Navy", _ct);
            var product = new Domain.Catalog.Product { Name = "POS tee " + style, StyleCode = style, CategoryId = category.Id };
            product.Variants.Add(new Domain.Catalog.ProductVariant { SizeId = size.Id, ColorId = color.Id, Sku = style + "-NVY-M", SellingPrice = 500m });
            db.Products.Add(product);
            await db.SaveChangesAsync(_ct);
            return (Style: style, Id: product.Id);
        });
        var (client, _) = await Data.CashierAsync(openRegister: true);
        using (client)
        {
            var menswear = await factory.QueryAsync(db => db.ItemGroups.Where(g => g.Name == "Menswear").Select(g => g.Id).SingleAsync(_ct));
            var kidswear = await factory.QueryAsync(db => db.ItemGroups.Where(g => g.Name == "Kidswear").Select(g => g.Id).SingleAsync(_ct));

            var all = await StylesAsync(client, "q=POS");
            Assert.Contains(inStock.Style, all);
            Assert.Contains(soldOut.Style, all);

            var stocked = await StylesAsync(client, "q=POS&inStock=true");
            Assert.Contains(inStock.Style, stocked);
            Assert.DoesNotContain(soldOut.Style, stocked);

            Assert.Contains(inStock.Style, await StylesAsync(client, $"q=POS&itemGroupId={menswear}")); // test items are shirts
            Assert.Empty(await StylesAsync(client, $"q=POS&itemGroupId={kidswear}"));
        }
    }

    [Fact]
    public async Task A_scanned_item_brings_its_main_photo_id()
    {
        var item = await Data.ItemAsync(price: 500m, stock: 2);
        var imageId = await factory.QueryAsync(async db =>
        {
            var productId = await db.ProductVariants.Where(v => v.Id == item.VariantId).Select(v => v.ProductId).SingleAsync(_ct);
            var image = new Domain.Catalog.ProductImage { ProductId = productId, FilePath = $"products/{Guid.NewGuid():N}.png", IsPrimary = true, SortOrder = 1 };
            db.ProductImages.Add(image);
            await db.SaveChangesAsync(_ct);
            return image.Id;
        });
        var (client, _) = await Data.CashierAsync(openRegister: true);
        using (client)
        {
            var scan = await client.GetFromJsonAsync<JsonElement>(new Uri($"/Sales/Pos/scan?code={item.Sku}", UriKind.Relative), _ct);

            Assert.Equal(imageId, scan.GetProperty("product").GetProperty("imageId").GetInt32());
        }
    }

    [Fact]
    public async Task A_salesperson_adds_a_customer_from_the_till_and_a_repeated_number_is_refused()
    {
        var (client, _) = await Data.CashierAsync(openRegister: true);
        using (client)
        {
            var token = await Data.PosTokenAsync(client);
            var phone = "017" + Random.Shared.Next(10_000_000, 99_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);

            var added = await Data.PostAsync(client, "/People/Customers/quick", new { name = "Ruma Begum", phone }, token);
            Assert.Equal(HttpStatusCode.OK, added.StatusCode);
            var customer = await added.Content.ReadFromJsonAsync<JsonElement>(_ct);
            Assert.StartsWith("CUS-", customer.GetProperty("code").GetString(), StringComparison.Ordinal);
            Assert.Equal(0m, customer.GetProperty("creditLimit").GetDecimal()); // no credit from the till
            Assert.True(await factory.QueryAsync(db => db.Customers.AnyAsync(c => c.FullName == "Ruma Begum", _ct)));

            var again = await Data.PostAsync(client, "/People/Customers/quick", new { name = "Someone Else", phone }, token);
            Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        }
    }

    [Fact]
    public async Task Without_customers_manage_the_till_cannot_add_customers()
    {
        var userName = $"inv{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, Roles.InventoryOfficer);
        using var officer = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Redirect, (await officer.SignInAsync(userName, SqliteWebApplicationFactory.Password)).StatusCode);
        var page = await officer.GetStringAsync(new Uri("/Catalog/Products", UriKind.Relative), _ct);
        var token = HtmlForms.AntiforgeryToken(page);

        var response = await Data.PostAsync(officer, "/People/Customers/quick", new { name = "Not Allowed", phone = "01800000000" }, token);

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.False(await factory.QueryAsync(db => db.Customers.AnyAsync(c => c.FullName == "Not Allowed", _ct)));
    }

    private async Task<List<string>> StylesAsync(HttpClient client, string query)
    {
        var products = await client.GetFromJsonAsync<JsonElement>(new Uri($"/Sales/Pos/products?{query}", UriKind.Relative), _ct);
        return products.EnumerateArray().Select(p => p.GetProperty("styleCode").GetString()!).ToList();
    }
}
