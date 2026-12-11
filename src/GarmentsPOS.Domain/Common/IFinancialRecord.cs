namespace GarmentsPOS.Domain.Common;

/// <summary>
/// Marks records that carry financial or stock history (sales, payments, receipts, stock transactions …).
/// They can never be deleted, softly or otherwise: they are cancelled, voided or reversed through their workflow.
/// </summary>
public interface IFinancialRecord
{
}
