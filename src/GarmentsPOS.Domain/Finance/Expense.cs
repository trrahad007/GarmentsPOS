using GarmentsPOS.Domain.Common;
using GarmentsPOS.Domain.Sales;

namespace GarmentsPOS.Domain.Finance;

/// <summary>What an expense was for (rent, electricity, salaries…), for reports. Deactivated, never deleted.</summary>
public sealed class ExpenseCategory : Entity
{
    public const int NameLength = 60;

    public required string Name { get; set; }

    public bool IsActive { get; set; } = true;

    public int SortOrder { get; set; }
}

public enum ExpenseStatus
{
    Posted,
    Voided,
}

/// <summary>
/// Money the shop spent (FIN-04). Posted on save, never edited; mistakes are voided with a reason. Cash paid from a
/// drawer is linked to that register session and lowers its expected cash (until voided while the session is open).
/// </summary>
public sealed class Expense : AuditableEntity, IFinancialRecord, IConcurrencyVersioned
{
    public const int DescriptionLength = 500;
    public const int ReferenceLength = 100;
    public const int ReasonLength = 500;

    public required string ExpenseNumber { get; set; }

    public int ExpenseCategoryId { get; set; }

    public ExpenseCategory? ExpenseCategory { get; set; }

    public decimal Amount { get; set; }

    /// <summary>The business date the money was spent (Asia/Dhaka).</summary>
    public DateOnly ExpenseDate { get; set; }

    public required string Description { get; set; }

    public int PaymentMethodId { get; set; }

    public PaymentMethod? PaymentMethod { get; set; }

    public string? Reference { get; set; }

    /// <summary>The open register session the cash came out of; null for non-cash or cash from outside a drawer.</summary>
    public int? CashRegisterSessionId { get; set; }

    public CashRegisterSession? CashRegisterSession { get; set; }

    public ExpenseStatus Status { get; set; }

    public DateTime RecordedAt { get; set; }

    public string? RecordedById { get; set; }

    public DateTime? VoidedAt { get; set; }

    public string? VoidedById { get; set; }

    public string? VoidReason { get; set; }

    public Guid Version { get; set; }
}
