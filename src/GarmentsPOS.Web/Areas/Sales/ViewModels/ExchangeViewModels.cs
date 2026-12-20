using GarmentsPOS.Application.Features.Sales;

namespace GarmentsPOS.Web.Areas.Sales.ViewModels;

public sealed class ExchangeItemInput
{
    public string? Code { get; set; }

    public int Quantity { get; set; }
}

public sealed class ExchangeInput
{
    public const int ItemRows = 4;

    public Guid Key { get; set; }

    public List<ReturnLineInput> Lines { get; set; } = [];

    public string? Reason { get; set; }

    public List<ExchangeItemInput> Items { get; set; } = [];

    public int? PaymentMethodId { get; set; }

    public decimal Amount { get; set; }

    public string? Reference { get; set; }

    public IReadOnlyList<ReturnLineRequest> ReturnLines() =>
        Lines.Select(l => new ReturnLineRequest(l.SaleLineId, l.Quantity, l.Condition, l.RejectionReasonId)).ToList();

    public IReadOnlyList<ExchangeItem> NewItems() => Items.Select(i => new ExchangeItem(i.Code, i.Quantity)).ToList();

    public IReadOnlyList<ExchangeItemInput> ItemRowsToShow()
    {
        var rows = Items.Where(i => !string.IsNullOrWhiteSpace(i.Code) || i.Quantity != 0).ToList();
        var target = Math.Max(ItemRows, rows.Count + 1); // computed once: always one empty row to add another item
        while (rows.Count < target)
        {
            rows.Add(new ExchangeItemInput());
        }

        return rows;
    }

    public ExchangeRequest ToRequest(int saleId) => new(Key, saleId, ReturnLines(), Reason, NewItems(),
        PaymentMethodId is { } method && Amount > 0m ? [new Tender(method, Amount, string.IsNullOrWhiteSpace(Reference) ? null : Reference.Trim())] : []);
}

public sealed record ExchangeFormViewModel(
    ReturnableSale Sale,
    IReadOnlyList<PosPaymentMethod> Methods,
    IReadOnlyList<(int Id, string Name)> DamageReasons,
    ExchangeInput Input,
    ExchangeQuote? Quote,
    IReadOnlyList<string> Errors,
    bool HasRegister)
{
    public ReturnLineInput? InputFor(int saleLineId) => Input.Lines.FirstOrDefault(l => l.SaleLineId == saleLineId);
}
