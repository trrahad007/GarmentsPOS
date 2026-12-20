using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Numbering;
using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Features.Sales;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Administration;
using GarmentsPOS.Domain.Finance;
using GarmentsPOS.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.Finance;

/// <summary>
/// Expenses (FIN-04; docs/BUSINESS_WORKFLOWS.md §6). Managers (<c>finance.expenses.manage</c>) record what the shop
/// spends, by category; cash can come out of their own open register, which lowers its expected cash. Posted expenses
/// are never edited or deleted: a mistake is voided with a reason. Holders of <c>finance.balances.view</c> can read them.
/// </summary>
public sealed class ExpenseService(
    IApplicationDbContext db,
    IDocumentNumberGenerator numbers,
    CashRegisterService registers,
    ICurrentUser currentUser,
    IClock clock,
    IBusinessCalendar calendar,
    IUserNames userNames)
{
    private bool CanManage => currentUser.HasPermission(Permissions.Finance.ExpensesManage);

    private bool CanRead => CanManage || currentUser.HasPermission(Permissions.Finance.BalancesView);

    public async Task<ExpenseForm?> GetFormAsync(CancellationToken cancellationToken = default)
    {
        if (!CanManage)
        {
            return null;
        }

        var categories = await db.ExpenseCategories.AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.SortOrder).ThenBy(c => c.Name)
            .Select(c => new ExpenseOption(c.Id, c.Name)).ToListAsync(cancellationToken).ConfigureAwait(false);
        var methods = await db.PaymentMethods.AsNoTracking().Where(m => m.IsActive && !m.IsInternal).OrderBy(m => m.SortOrder)
            .Select(m => new ExpenseMethodOption(m.Id, m.Name, m.IsCash, m.RequiresReference)).ToListAsync(cancellationToken).ConfigureAwait(false);
        var session = await OwnOpenSessionAsync(cancellationToken).ConfigureAwait(false);
        decimal? drawer = session is null ? null : await registers.ExpectedCashInOpenSessionAsync(session.Value.Id, cancellationToken).ConfigureAwait(false);
        return new ExpenseForm(categories, methods, session?.Register, drawer, calendar.Today);
    }

    public async Task<Result<int>> CreateAsync(ExpenseRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!CanManage)
        {
            return Result<int>.Fail(ExpenseErrors.Forbidden, "Only a manager can record expenses.");
        }

        var description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        var reference = string.IsNullOrWhiteSpace(request.Reference) ? null : request.Reference.Trim();
        var date = request.ExpenseDate ?? calendar.Today;
        var error = request.Amount <= 0m || decimal.Round(request.Amount, 2) != request.Amount
                ? new Error("expense.amount", "Enter an amount above 0, in taka and paisa.")
            : description is null ? new Error("expense.description", "Say what the money was spent on.")
            : description.Length > Expense.DescriptionLength ? new Error("expense.description", $"Use {Expense.DescriptionLength} characters or fewer.")
            : reference is { Length: > Expense.ReferenceLength } ? new Error("expense.reference", $"Use {Expense.ReferenceLength} characters or fewer for the reference.")
            : date > calendar.Today ? new Error("expense.date", "An expense can't be dated in the future.")
            : null;
        if (error is not null)
        {
            return Result<int>.Fail(error);
        }

        if (!await db.ExpenseCategories.AnyAsync(c => c.Id == request.ExpenseCategoryId && c.IsActive, cancellationToken).ConfigureAwait(false))
        {
            return Result<int>.Fail("expense.category", "Choose a category.");
        }

        var method = await db.PaymentMethods.AsNoTracking().Where(m => m.Id == request.PaymentMethodId && m.IsActive && !m.IsInternal)
            .Select(m => new { m.Name, m.IsCash, m.RequiresReference }).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (method is null)
        {
            return Result<int>.Fail("expense.method", "Choose how it was paid.");
        }

        if (method.RequiresReference && reference is null)
        {
            return Result<int>.Fail("expense.reference", $"Enter the {method.Name} reference.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        int? sessionId = null;
        if (request.FromDrawer)
        {
            if (!method.IsCash)
            {
                return Result<int>.Fail("expense.drawer", "Only cash can come out of the register.");
            }

            var session = await OwnOpenSessionAsync(cancellationToken).ConfigureAwait(false);
            if (session is null)
            {
                return Result<int>.Fail("expense.drawer", "You don't have a register open. Open one, or record the cash as paid from outside the drawer.");
            }

            var inDrawer = await registers.ExpectedCashInOpenSessionAsync(session.Value.Id, cancellationToken).ConfigureAwait(false) ?? 0m;
            if (request.Amount > inDrawer)
            {
                return Result<int>.Fail("expense.drawer", $"{session.Value.Register} should only hold ৳{inDrawer:N2}.");
            }

            sessionId = session.Value.Id;
        }

        var expense = new Expense
        {
            ExpenseNumber = await numbers.NextAsync(DocumentType.Expense, cancellationToken).ConfigureAwait(false),
            ExpenseCategoryId = request.ExpenseCategoryId,
            Amount = request.Amount,
            ExpenseDate = date,
            Description = description!,
            PaymentMethodId = request.PaymentMethodId,
            Reference = reference,
            CashRegisterSessionId = sessionId,
            Status = ExpenseStatus.Posted,
            RecordedAt = clock.UtcNow,
            RecordedById = currentUser.UserId,
        };
        db.Expenses.Add(expense);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return Result<int>.Success(expense.Id);
    }

    public async Task<Result> VoidAsync(int id, Guid version, string? reason, CancellationToken cancellationToken = default)
    {
        if (!CanManage)
        {
            return Result.Fail(ExpenseErrors.Forbidden, "Only a manager can void expenses.");
        }

        var cleanReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (cleanReason is null || cleanReason.Length > Expense.ReasonLength)
        {
            return Result.Fail("expense.void_reason", cleanReason is null ? "Say why the expense is being voided." : $"Use {Expense.ReasonLength} characters or fewer.");
        }

        var expense = await db.Expenses.SingleOrDefaultAsync(e => e.Id == id, cancellationToken).ConfigureAwait(false);
        if (expense is null)
        {
            return Result.Fail(ExpenseErrors.NotFound, "That expense doesn't exist.");
        }

        if (expense.Status == ExpenseStatus.Voided)
        {
            return Result.Fail("expense.voided", $"{expense.ExpenseNumber} is already voided.");
        }

        if (expense.Version != version)
        {
            return Result.Fail("expense.changed", $"{expense.ExpenseNumber} changed while you were looking at it. Check it and try again.");
        }

        expense.Status = ExpenseStatus.Voided;
        expense.VoidedAt = clock.UtcNow;
        expense.VoidedById = currentUser.UserId;
        expense.VoidReason = cleanReason;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    public async Task<ExpenseList> ListAsync(ExpenseQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!CanRead)
        {
            return new ExpenseList(new PagedResult<ExpenseRow>([], 1, query.PageSize ?? PageRequest.DefaultPageSize, 0), 0m);
        }

        var expenses = db.Expenses.AsNoTracking();
        if (query.From is { } from)
        {
            expenses = expenses.Where(e => e.ExpenseDate >= from);
        }

        if (query.To is { } to)
        {
            expenses = expenses.Where(e => e.ExpenseDate <= to);
        }

        if (query.CategoryId is { } category)
        {
            expenses = expenses.Where(e => e.ExpenseCategoryId == category);
        }

        if (query.Status is { } status)
        {
            expenses = expenses.Where(e => e.Status == status);
        }

        // Summed in memory: SQLite can't SUM decimals.
        var posted = (await expenses.Where(e => e.Status == ExpenseStatus.Posted).Select(e => e.Amount).ToListAsync(cancellationToken).ConfigureAwait(false)).Sum();
        var page = await expenses.OrderByDescending(e => e.ExpenseDate).ThenByDescending(e => e.Id)
            .Select(e => new ExpenseRow(e.Id, e.ExpenseNumber, e.ExpenseDate, e.ExpenseCategory!.Name, e.Description, e.PaymentMethod!.Name,
                e.CashRegisterSessionId != null, e.Amount, e.Status))
            .ToPagedResultAsync(new PageRequest(query.Page, query.PageSize), cancellationToken).ConfigureAwait(false);
        return new ExpenseList(page, posted);
    }

    public async Task<ExpenseDetails?> GetAsync(int id, CancellationToken cancellationToken = default)
    {
        if (!CanRead)
        {
            return null;
        }

        var e = await db.Expenses.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new
            {
                x.Id, x.ExpenseNumber, x.ExpenseDate, Category = x.ExpenseCategory!.Name, x.Description, Method = x.PaymentMethod!.Name, x.Reference,
                x.Amount, x.Status, x.CashRegisterSessionId, Register = x.CashRegisterSession == null ? null : x.CashRegisterSession.CashRegister!.Name,
                x.RecordedAt, x.RecordedById, x.VoidedAt, x.VoidedById, x.VoidReason, x.Version,
            })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (e is null)
        {
            return null;
        }

        var names = await userNames.GetAsync(new[] { e.RecordedById, e.VoidedById }.OfType<string>().Distinct().ToList(), cancellationToken).ConfigureAwait(false);
        string? Name(string? userId) => userId is null ? null : names.GetValueOrDefault(userId);
        return new ExpenseDetails(e.Id, e.ExpenseNumber, e.ExpenseDate, e.Category, e.Description, e.Method, e.Reference, e.Amount, e.Status,
            e.CashRegisterSessionId, e.Register, calendar.ToLocalTime(e.RecordedAt), Name(e.RecordedById),
            e.VoidedAt is { } v ? calendar.ToLocalTime(v) : null, Name(e.VoidedById), e.VoidReason, e.Version,
            CanManage && e.Status == ExpenseStatus.Posted);
    }

    public async Task<IReadOnlyList<ExpenseOption>> CategoriesForFilterAsync(CancellationToken cancellationToken = default) =>
        await db.ExpenseCategories.AsNoTracking().OrderBy(c => c.SortOrder).ThenBy(c => c.Name).Select(c => new ExpenseOption(c.Id, c.Name))
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<ExpenseCategoryRow>> ListCategoriesAsync(CancellationToken cancellationToken = default)
    {
        if (!CanManage)
        {
            return [];
        }

        return await db.ExpenseCategories.AsNoTracking().OrderBy(c => c.SortOrder).ThenBy(c => c.Name)
            .Select(c => new ExpenseCategoryRow(c.Id, c.Name, c.IsActive, db.Expenses.Count(e => e.ExpenseCategoryId == c.Id)))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Adds a category (id null) or renames/activates/deactivates one. Categories are never deleted.</summary>
    public async Task<Result<int>> SaveCategoryAsync(int? id, string? name, bool isActive, CancellationToken cancellationToken = default)
    {
        if (!CanManage)
        {
            return Result<int>.Fail(ExpenseErrors.Forbidden, "Only a manager can change expense categories.");
        }

        var clean = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        if (clean is null || clean.Length > ExpenseCategory.NameLength)
        {
            return Result<int>.Fail("expense.category_name", clean is null ? "Enter a name." : $"Use {ExpenseCategory.NameLength} characters or fewer.");
        }

        var lower = clean.ToUpperInvariant();
        var taken = (await db.ExpenseCategories.AsNoTracking().Where(c => c.Id != id).Select(c => c.Name).ToListAsync(cancellationToken).ConfigureAwait(false))
            .Any(n => n.ToUpperInvariant() == lower);
        if (taken)
        {
            return Result<int>.Fail("expense.category_name", $"There is already a category called \"{clean}\".");
        }

        ExpenseCategory category;
        if (id is { } existing)
        {
            var found = await db.ExpenseCategories.SingleOrDefaultAsync(c => c.Id == existing, cancellationToken).ConfigureAwait(false);
            if (found is null)
            {
                return Result<int>.Fail(ExpenseErrors.NotFound, "That category doesn't exist.");
            }

            category = found;
            category.Name = clean;
            category.IsActive = isActive;
        }
        else
        {
            var last = await db.ExpenseCategories.Select(c => (int?)c.SortOrder).MaxAsync(cancellationToken).ConfigureAwait(false) ?? 0;
            category = new ExpenseCategory { Name = clean, IsActive = true, SortOrder = last + 10 };
            db.ExpenseCategories.Add(category);
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result<int>.Success(category.Id);
    }

    private async Task<(int Id, string Register)?> OwnOpenSessionAsync(CancellationToken cancellationToken)
    {
        if (currentUser.EmployeeId is not { } employeeId)
        {
            return null;
        }

        var session = await db.CashRegisterSessions.AsNoTracking()
            .Where(s => s.OpenedByEmployeeId == employeeId && s.Status == CashRegisterSessionStatus.Open)
            .Select(s => new { s.Id, s.CashRegister!.Name }).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return session is null ? null : (session.Id, session.Name);
    }
}
