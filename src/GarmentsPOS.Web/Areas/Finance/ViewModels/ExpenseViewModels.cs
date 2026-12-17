using GarmentsPOS.Application.Features.Finance;
using GarmentsPOS.Domain.Finance;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace GarmentsPOS.Web.Areas.Finance.ViewModels;

public sealed record ExpenseListViewModel(ExpenseList List, ExpenseQuery Query, IReadOnlyList<ExpenseOption> Categories, bool CanCreate)
{
    public bool IsFiltered => Query.From is not null || Query.To is not null || Query.CategoryId is not null || Query.Status is not null;
}

public sealed class ExpenseFormViewModel
{
    [BindNever]
    public ExpenseForm? Form { get; set; }

    public int ExpenseCategoryId { get; set; }

    public decimal Amount { get; set; }

    public DateOnly? ExpenseDate { get; set; }

    public string? Description { get; set; }

    public int PaymentMethodId { get; set; }

    public string? Reference { get; set; }

    public bool FromDrawer { get; set; }

    [BindNever]
    public List<string> Errors { get; } = [];

    public ExpenseRequest ToRequest() => new(ExpenseCategoryId, Amount, ExpenseDate, Description, PaymentMethodId, Reference, FromDrawer);
}

public sealed class ExpenseDetailsViewModel(ExpenseDetails expense)
{
    public ExpenseDetails Expense { get; } = expense;

    public List<string> Errors { get; } = [];

    public string? VoidReason { get; set; }
}

public sealed record ExpenseCategoriesViewModel(IReadOnlyList<ExpenseCategoryRow> Categories, IReadOnlyList<string> Errors, string? NewName);

public static class ExpenseLabels
{
    public static (string Text, string Badge) Status(ExpenseStatus status) => status == ExpenseStatus.Voided
        ? ("Voided", "gp-badge--danger")
        : ("Posted", "gp-badge--success");
}
