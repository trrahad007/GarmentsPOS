using System.Net;
using ClosedXML.Excel;
using GarmentsPOS.Application.Common.Exports;
using GarmentsPOS.Application.Security;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;

namespace GarmentsPOS.IntegrationTests.Reports;

/// <summary>Excel downloads and print buttons on report pages (RPT-06).</summary>
public sealed class ReportExportPagesTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private async Task<HttpClient> SignedInAsync(string role)
    {
        var userName = $"rex{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, role);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Redirect, (await client.SignInAsync(userName, SqliteWebApplicationFactory.Password)).StatusCode);
        return client;
    }

    private async Task<XLWorkbook> DownloadAsync(HttpClient client, string path, string fileStart)
    {
        var response = await client.GetAsync(new Uri(path, UriKind.Relative), _ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(ISpreadsheetWriter.ContentType, response.Content.Headers.ContentType?.MediaType);
        Assert.StartsWith(fileStart, response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName, StringComparison.Ordinal);
        return new XLWorkbook(new MemoryStream(await response.Content.ReadAsByteArrayAsync(_ct)));
    }

    [Theory]
    [InlineData("/Reports/Sales/export?preset=Custom&from=2026-12-01&to=2026-12-31", "sales-report-2026-12-01-to-2026-12-31", "By day")]
    [InlineData("/Reports/ProfitAndLoss/export?preset=ThisMonth", "profit-and-loss-", "Summary")]
    [InlineData("/Reports/Purchasing/export?preset=ThisMonth", "purchasing-report-", "By supplier")]
    [InlineData("/Reports/Inventory/export?preset=Last30Days", "inventory-report-", "By warehouse")]
    [InlineData("/Reports/Employees/export?preset=ThisMonth", "employee-sales-", "By salesperson")]
    public async Task A_manager_downloads_every_report_as_Excel(string path, string fileStart, string firstSheet)
    {
        using var manager = await SignedInAsync(Roles.Manager);

        using var workbook = await DownloadAsync(manager, path, fileStart);

        Assert.Equal(firstSheet, workbook.Worksheets.First().Name);
    }

    [Fact]
    public async Task An_inventory_officer_gets_the_purchasing_file_without_money_owed()
    {
        using var officer = await SignedInAsync(Roles.InventoryOfficer);

        using var workbook = await DownloadAsync(officer, "/Reports/Purchasing/export", "purchasing-report-");

        var sheet = workbook.Worksheet("By supplier");
        var headerRow = sheet.RowsUsed().First(r => r.Cell(1).GetString() == "Supplier"); // after the title and notes
        var headers = headerRow.CellsUsed().Select(c => c.GetString()).ToList();
        Assert.Contains("Accepted", headers);
        Assert.DoesNotContain("Owed now", headers);
        Assert.DoesNotContain("Paid", headers);
    }

    [Fact]
    public async Task Sales_staff_print_their_own_report_but_cannot_download_it()
    {
        using var seller = await SignedInAsync(Roles.SalesEmployee);

        var page = await seller.GetStringAsync(new Uri("/Reports/Sales", UriKind.Relative), _ct);
        Assert.Contains("data-gp-print", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Download Excel", page, StringComparison.Ordinal);

        var response = await seller.GetAsync(new Uri("/Reports/Sales/export", UriKind.Relative), _ct);
        Assert.StartsWith("http://localhost/Account/AccessDenied", response.Headers.Location?.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_bad_range_returns_to_the_page_instead_of_a_file()
    {
        using var manager = await SignedInAsync(Roles.Manager);

        var response = await manager.GetAsync(new Uri("/Reports/Inventory/export?preset=Custom&from=2026-12-10&to=2026-12-01", UriKind.Relative), _ct);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith("/Reports/Inventory?", response.Headers.Location?.OriginalString, StringComparison.Ordinal);
        Assert.Contains("Download Excel", await manager.GetStringAsync(new Uri("/Reports/Inventory", UriKind.Relative), _ct), StringComparison.Ordinal);
    }
}
