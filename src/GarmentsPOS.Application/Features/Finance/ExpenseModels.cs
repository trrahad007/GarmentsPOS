using GarmentsPOS.Domain.Finance;

namespace GarmentsPOS.Application.Features.Finance;

public sealed record ExpenseRequest(
    int ExpenseCategoryId,
    decimal Amount,
    DateOnly? ExpenseDate,
    string? Description,
    int PaymentMethodId,
    string? Reference = null,
    bool FromDrawer = false);

public sealed record ExpenseOption(int Id, string Name);

public sealed record ExpenseMethodOption(int Id, string Name, bool IsCash, bool RequiresReference);

/// <summary>What the form offers: active categories and methods, and the recorder's open drawer, if any.</summary>
public sealed record ExpenseForm(
    IReadOnlyList<ExpenseOption> Categories,
    IReadOnlyList<ExpenseMethodOption> Methods,
    string? OpenRegister,
    decimal? DrawerCash,
    DateOnly Today);

public sealed record ExpenseQuery(DateOnly? From = null, DateOnly? To = null, int? CategoryId = null, ExpenseStatus? Status = null, int? Page = null, int? PageSize = null);

public sealed record ExpenseRow(
    int Id,
    string ExpenseNumber,
    DateOnly ExpenseDate,
    string Category,
    string Description,
    string Method,
    bool FromDrawer,
    decimal Amount,
    ExpenseStatus Status);

/// <summary>A page of expenses and the posted total of everything that matches (not just this page).</summary>
public sealed record ExpenseList(Common.Paging.PagedResult<ExpenseRow> Rows, decimal PostedTotal);

public sealed record ExpenseDetails(
    int Id,
    string ExpenseNumber,
    DateOnly ExpenseDate,
    string Category,
    string Description,
    string Method,
    string? Reference,
    decimal Amount,
    ExpenseStatus Status,
    int? CashRegisterSessionId,
    string? RegisterName,
    DateTime RecordedAtLocal,
    string? RecordedBy,
    DateTime? VoidedAtLocal,
    string? VoidedBy,
    string? VoidReason,
    Guid Version,
    bool CanVoid);

public sealed record ExpenseCategoryRow(int Id, string Name, bool IsActive, int ExpenseCount);

public static class ExpenseErrors
{
    public const string Forbidden = "expense.forbidden";
    public const string NotFound = "expense.not_found";
}
