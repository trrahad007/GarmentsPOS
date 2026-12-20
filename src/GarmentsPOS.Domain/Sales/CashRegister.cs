using GarmentsPOS.Domain.Common;
using GarmentsPOS.Domain.Inventory;
using GarmentsPOS.Domain.People;

namespace GarmentsPOS.Domain.Sales;

/// <summary>How customers pay: Cash, Card, bKash … Cash methods count towards the drawer at closing.</summary>
public sealed class PaymentMethod : Entity
{
    public const int NameLength = 50;
    public const int CodeLength = 20;

    public required string Name { get; set; }

    /// <summary>Stable short code (CASH, CARD, BKASH …).</summary>
    public required string Code { get; set; }

    /// <summary>Money that goes into the drawer, so it is counted when the register closes.</summary>
    public bool IsCash { get; set; }

    /// <summary>Card slip number or mobile-banking transaction ID required.</summary>
    public bool RequiresReference { get; set; }

    /// <summary>A method the system uses itself (exchange credit): never offered on forms, refused unless the caller allows it.</summary>
    public bool IsInternal { get; set; }

    public bool IsActive { get; set; } = true;

    public int SortOrder { get; set; }
}

/// <summary>A till (Counter 1, Counter 2). Sales through it take stock from its warehouse.</summary>
public sealed class CashRegister : Entity
{
    public const int NameLength = 50;

    public required string Name { get; set; }

    public int WarehouseId { get; set; }

    public Warehouse? Warehouse { get; set; }

    public bool IsActive { get; set; } = true;
}

public enum CashRegisterSessionStatus
{
    Open,
    Closed,
}

/// <summary>
/// One shift on a register (docs/BUSINESS_WORKFLOWS.md §2): opened by an employee with a float, closed with the cash
/// counted. Only one open session per register and per employee (filtered unique indexes). Financial record: never
/// deleted.
/// </summary>
public sealed class CashRegisterSession : AuditableEntity, IFinancialRecord, IConcurrencyVersioned
{
    public const string OpenStatusFilter = "[Status] = 'Open'";
    public const int NotesLength = 500;

    public int CashRegisterId { get; set; }

    public CashRegister? CashRegister { get; set; }

    /// <summary>The employee who opened the shift; only they sell through it or close it (a manager may force-close).</summary>
    public int OpenedByEmployeeId { get; set; }

    public Employee? OpenedByEmployee { get; set; }

    public DateTime OpenedAt { get; set; }

    /// <summary>Business date (Asia/Dhaka) the shift started.</summary>
    public DateOnly BusinessDate { get; set; }

    public decimal OpeningFloat { get; set; }

    public string? OpeningNotes { get; set; }

    public CashRegisterSessionStatus Status { get; set; } = CashRegisterSessionStatus.Open;

    public DateTime? ClosedAt { get; set; }

    public string? ClosedById { get; set; }

    /// <summary>Cash the drawer should hold at closing.</summary>
    public decimal? ExpectedCash { get; set; }

    public decimal? CountedCash { get; set; }

    /// <summary>Counted − expected: negative means cash is missing.</summary>
    public decimal? Variance { get; set; }

    public string? ClosingNotes { get; set; }

    /// <summary>Set when someone other than the opener (a manager) closed the session, with their reason.</summary>
    public string? ForceCloseReason { get; set; }

    public Guid Version { get; set; }
}
