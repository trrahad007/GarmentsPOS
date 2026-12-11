using GarmentsPOS.Application.Common.Numbering;
using GarmentsPOS.Domain.Administration;
using GarmentsPOS.UnitTests.Support;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.UnitTests.Numbering;

public sealed class DocumentNumberGeneratorTests : IAsyncLifetime
{
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Theory]
    [InlineData(DocumentType.Invoice, "INV-2026-000001")]
    [InlineData(DocumentType.PurchaseOrder, "PO-2026-000001")]
    [InlineData(DocumentType.GoodsReceipt, "GRN-2026-000001")]
    [InlineData(DocumentType.SalesReturn, "SR-2026-000001")]
    [InlineData(DocumentType.PurchaseReturn, "PR-2026-000001")]
    [InlineData(DocumentType.Payment, "PAY-2026-000001")]
    [InlineData(DocumentType.Expense, "EXP-2026-000001")]
    [InlineData(DocumentType.StockAdjustment, "ADJ-2026-000001")]
    [InlineData(DocumentType.StockTransfer, "TRF-2026-000001")]
    public async Task First_number_of_each_document_type_uses_its_prefix(DocumentType type, string expected)
    {
        Assert.Equal(expected, await _host.Numbers.NextAsync(type, _ct));
    }

    [Fact]
    public async Task Numbers_increase_per_type_independently()
    {
        var invoices = new[]
        {
            await _host.Numbers.NextAsync(DocumentType.Invoice, _ct),
            await _host.Numbers.NextAsync(DocumentType.Invoice, _ct),
        };
        var payment = await _host.Numbers.NextAsync(DocumentType.Payment, _ct);
        var third = await _host.Numbers.NextAsync(DocumentType.Invoice, _ct);

        Assert.Equal(["INV-2026-000001", "INV-2026-000002"], invoices);
        Assert.Equal("PAY-2026-000001", payment);
        Assert.Equal("INV-2026-000003", third);
    }

    [Fact]
    public async Task Numbering_restarts_in_a_new_business_year()
    {
        await _host.Numbers.NextAsync(DocumentType.Invoice, _ct);
        await _host.Numbers.NextAsync(DocumentType.Invoice, _ct);

        _host.Clock.UtcNow = new DateTime(2026, 12, 31, 18, 0, 0, DateTimeKind.Utc); // 1 Jan 2027, 00:00 in Dhaka

        Assert.Equal("INV-2027-000001", await _host.Numbers.NextAsync(DocumentType.Invoice, _ct));
    }

    [Fact]
    public async Task Taking_a_number_does_not_save_the_callers_pending_changes()
    {
        _host.Db.Settings.Add(new Setting { Key = "Pending.Change", Value = "not yet" });

        await _host.Numbers.NextAsync(DocumentType.Invoice, _ct);

        Assert.Empty(await _host.Db.Settings.AsNoTracking().ToListAsync(_ct));
    }

    [Fact]
    public void Format_pads_to_six_digits_and_grows_beyond()
    {
        Assert.Equal("INV-2026-000042", DocumentNumberFormat.Format(DocumentType.Invoice, 2026, 42));
        Assert.Equal("INV-2026-1234567", DocumentNumberFormat.Format(DocumentType.Invoice, 2026, 1_234_567));
    }
}
