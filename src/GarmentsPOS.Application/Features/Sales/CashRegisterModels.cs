using GarmentsPOS.Domain.Sales;

namespace GarmentsPOS.Application.Features.Sales;

/// <summary>A till and who, if anyone, is working on it now.</summary>
public sealed record RegisterOption(int Id, string Name, string WarehouseName, int? OpenSessionId, string? OpenedBy, DateTime? OpenedAtLocal)
{
    public bool IsFree => OpenSessionId is null;
}

/// <summary>
/// How the cash expected in the drawer is made up: the opening float, plus cash received (sales, dues), minus cash
/// paid out (refunds, supplier payments) and cash expenses paid from the drawer through this session.
/// </summary>
public sealed record CashSummary(decimal OpeningFloat, decimal CashIn = 0m, decimal CashOut = 0m, decimal Expenses = 0m)
{
    public decimal ExpectedCash => OpeningFloat + CashIn - CashOut - Expenses;
}

public sealed record RegisterSessionDetails(
    int Id,
    int CashRegisterId,
    string RegisterName,
    string WarehouseName,
    string? OpenedBy,
    DateTime OpenedAtLocal,
    DateOnly BusinessDate,
    decimal OpeningFloat,
    string? OpeningNotes,
    CashRegisterSessionStatus Status,
    DateTime? ClosedAtLocal,
    string? ClosedBy,
    decimal? ExpectedCash,
    decimal? CountedCash,
    decimal? Variance,
    string? ClosingNotes,
    string? ForceCloseReason,
    Guid Version,
    bool IsMine,
    CashSummary Cash);

public sealed record RegisterSessionQuery(CashRegisterSessionStatus? Status = null, DateOnly? From = null, DateOnly? To = null, int? Page = null, int? PageSize = null);

public sealed record RegisterSessionRow(
    int Id,
    string RegisterName,
    string? OpenedBy,
    DateTime OpenedAtLocal,
    DateTime? ClosedAtLocal,
    decimal OpeningFloat,
    decimal? ExpectedCash,
    decimal? CountedCash,
    decimal? Variance,
    CashRegisterSessionStatus Status,
    bool ForceClosed);
