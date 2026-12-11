using GarmentsPOS.Domain.Administration;

namespace GarmentsPOS.Application.Common.Numbering;

/// <summary>
/// Issues document numbers (<c>INV-2026-000001</c>). Call it inside the transaction that saves the document:
/// if that transaction rolls back, the number is not consumed. Numbers never repeat, even across tills.
/// </summary>
public interface IDocumentNumberGenerator
{
    Task<string> NextAsync(DocumentType type, CancellationToken cancellationToken = default);
}

public static class DocumentNumberFormat
{
    public static string Prefix(DocumentType type) => type switch
    {
        DocumentType.Invoice => "INV",
        DocumentType.PurchaseOrder => "PO",
        DocumentType.GoodsReceipt => "GRN",
        DocumentType.SalesReturn => "SR",
        DocumentType.PurchaseReturn => "PR",
        DocumentType.Payment => "PAY",
        DocumentType.Expense => "EXP",
        DocumentType.StockAdjustment => "ADJ",
        DocumentType.StockTransfer => "TRF",
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown document type."),
    };

    public static string Format(DocumentType type, int year, long number) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Prefix(type)}-{year}-{number:D6}");
}
