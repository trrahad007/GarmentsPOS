using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Common.Settings;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Features.Notifications;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Administration;
using GarmentsPOS.Domain.Finance;
using GarmentsPOS.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.Sales;

/// <summary>
/// Register shifts (POS-01; docs/BUSINESS_WORKFLOWS.md §2 "Open register" and "Close register"). An employee opens a
/// session on a free till with an opening float and closes it by counting the drawer; the variance (counted −
/// expected) is recorded and managers are told when it is over the threshold. Only the opener works in or closes a
/// session; a manager (<c>register.view.all</c>) may force-close it with a reason. The database allows one open
/// session per register and one per employee, so two tills racing can't both win.
/// </summary>
public sealed class CashRegisterService(
    IApplicationDbContext db,
    ICurrentUser currentUser,
    IClock clock,
    IBusinessCalendar calendar,
    IUserNames userNames,
    AppSettings settings,
    NotificationService notifications)
{
    public const decimal MaxCashAmount = 10_000_000m;

    private static readonly Error NotFound = new("register.not_found", "That register session doesn't exist.");

    /// <summary>Active registers, with the session currently open on each.</summary>
    public async Task<IReadOnlyList<RegisterOption>> RegistersAsync(CancellationToken cancellationToken = default)
    {
        var registers = await db.CashRegisters.AsNoTracking().Where(r => r.IsActive).OrderBy(r => r.Name)
            .Select(r => new { r.Id, r.Name, WarehouseName = r.Warehouse!.Name })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var open = await db.CashRegisterSessions.AsNoTracking().Where(s => s.Status == CashRegisterSessionStatus.Open)
            .Select(s => new { s.Id, s.CashRegisterId, s.OpenedAt, OpenedBy = s.OpenedByEmployee == null ? null : s.OpenedByEmployee.FullName })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return registers.Select(r =>
        {
            var session = open.FirstOrDefault(s => s.CashRegisterId == r.Id);
            return new RegisterOption(r.Id, r.Name, r.WarehouseName, session?.Id, session?.OpenedBy,
                session is null ? null : calendar.ToLocalTime(session.OpenedAt));
        }).ToList();
    }

    /// <summary>The signed-in employee's open session, if any.</summary>
    public async Task<RegisterSessionDetails?> MyOpenSessionAsync(CancellationToken cancellationToken = default)
    {
        if (currentUser.EmployeeId is not { } employeeId)
        {
            return null;
        }

        var id = await db.CashRegisterSessions.AsNoTracking()
            .Where(s => s.OpenedByEmployeeId == employeeId && s.Status == CashRegisterSessionStatus.Open)
            .Select(s => (int?)s.Id).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return id is { } sessionId ? await GetAsync(sessionId, cancellationToken).ConfigureAwait(false) : null;
    }

    /// <summary>Opens a shift on a free register for the signed-in employee. Returns the session id.</summary>
    public async Task<Result<int>> OpenAsync(int registerId, decimal openingFloat, string? notes, CancellationToken cancellationToken = default)
    {
        if (currentUser.EmployeeId is not { } employeeId)
        {
            return Fail("register.no_employee", "Your login isn't linked to an employee record, so it can't open a register. Ask an administrator to link it.");
        }

        if (AmountError(openingFloat, "opening float") is { } amountError)
        {
            return Result<int>.Fail(amountError);
        }

        var cleanNotes = Clean(notes);
        if (cleanNotes is { Length: > CashRegisterSession.NotesLength })
        {
            return Fail("register.notes", $"Use {CashRegisterSession.NotesLength} characters or fewer for the notes.");
        }

        var register = await db.CashRegisters.AsNoTracking().Where(r => r.Id == registerId)
            .Select(r => new { r.Name, r.IsActive, WarehouseActive = r.Warehouse!.IsActive })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (register is not { IsActive: true })
        {
            return Fail("register.register", "Choose an active register.");
        }

        if (!register.WarehouseActive)
        {
            return Fail("register.register", $"{register.Name} sells from a warehouse that is inactive. Ask a manager to fix the register first.");
        }

        if (await ConflictAsync(registerId, employeeId, register.Name, cancellationToken).ConfigureAwait(false) is { } conflict)
        {
            return Result<int>.Fail(conflict);
        }

        var session = new CashRegisterSession
        {
            CashRegisterId = registerId,
            OpenedByEmployeeId = employeeId,
            OpenedAt = clock.UtcNow,
            BusinessDate = calendar.Today,
            OpeningFloat = openingFloat,
            OpeningNotes = cleanNotes,
        };
        db.CashRegisterSessions.Add(session);
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException)
        {
            // Someone opened the same register (or this employee another one) a moment ago: the unique indexes refused
            // the second open session. Report it like the check above would have.
            db.CashRegisterSessions.Remove(session); // an added, unsaved row: this only stops tracking it
            if (await ConflictAsync(registerId, employeeId, register.Name, cancellationToken).ConfigureAwait(false) is { } raced)
            {
                return Result<int>.Fail(raced);
            }

            throw;
        }

        return Result<int>.Success(session.Id);
    }

    /// <summary>
    /// Closes a session with the cash counted in the drawer. The opener closes their own; anyone else needs
    /// <c>register.view.all</c> and a reason.
    /// </summary>
    public async Task<Result> CloseAsync(int sessionId, Guid version, decimal countedCash, string? notes, string? forceReason, CancellationToken cancellationToken = default)
    {
        var session = await db.CashRegisterSessions.Include(s => s.CashRegister)
            .SingleOrDefaultAsync(s => s.Id == sessionId, cancellationToken).ConfigureAwait(false);
        var isMine = session is not null && currentUser.EmployeeId is { } me && session.OpenedByEmployeeId == me;
        if (session is null || (!isMine && !currentUser.HasPermission(Permissions.Sales.RegisterViewAll)))
        {
            return Result.Fail(NotFound);
        }

        var registerName = session.CashRegister?.Name ?? "The register";
        if (session.Status == CashRegisterSessionStatus.Closed)
        {
            return Result.Fail("register.closed", $"This session on {registerName} is already closed.");
        }

        if (session.Version != version)
        {
            return Result.Fail("register.changed", "This session changed while you were counting. Check the figures and close it again.");
        }

        if (AmountError(countedCash, "counted cash") is { } amountError)
        {
            return Result.Fail(amountError);
        }

        var cleanNotes = Clean(notes);
        var reason = Clean(forceReason);
        if (cleanNotes is { Length: > CashRegisterSession.NotesLength } || reason is { Length: > CashRegisterSession.NotesLength })
        {
            return Result.Fail("register.notes", $"Use {CashRegisterSession.NotesLength} characters or fewer for notes and reasons.");
        }

        if (!isMine && reason is null)
        {
            return Result.Fail("register.reason", "You're closing someone else's session: say why, for example \"Shift ended without closing\".");
        }

        var cash = await CashSummaryForAsync(session.Id, session.OpeningFloat, cancellationToken).ConfigureAwait(false);
        session.Status = CashRegisterSessionStatus.Closed;
        session.ClosedAt = clock.UtcNow;
        session.ClosedById = currentUser.UserId;
        session.ExpectedCash = cash.ExpectedCash;
        session.CountedCash = countedCash;
        session.Variance = countedCash - cash.ExpectedCash;
        session.ClosingNotes = cleanNotes;
        session.ForceCloseReason = isMine ? null : reason;

        var threshold = await settings.GetRegisterVarianceThresholdAsync(cancellationToken).ConfigureAwait(false);
        if (Math.Abs(session.Variance.Value) > threshold)
        {
            var variance = session.Variance.Value;
            await notifications.QueueForRoleAsync(Roles.Manager, new NotificationMessage(
                $"{registerName} closed {(variance < 0 ? "short" : "over")} by ৳{Math.Abs(variance):N2}",
                $"Expected ৳{cash.ExpectedCash:N2}, counted ৳{countedCash:N2}.{(cleanNotes is null ? "" : $" Note: {cleanNotes}")}",
                $"/Sales/Register/Sessions/{session.Id}", NotificationSeverity.Warning), cancellationToken).ConfigureAwait(false);
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    /// <summary>A session: its opener sees it, and so do holders of <c>register.view.all</c>; otherwise null (404).</summary>
    public async Task<RegisterSessionDetails?> GetAsync(int id, CancellationToken cancellationToken = default)
    {
        var s = await db.CashRegisterSessions.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new
            {
                x.Id, x.CashRegisterId, RegisterName = x.CashRegister!.Name, WarehouseName = x.CashRegister.Warehouse!.Name,
                OpenedBy = x.OpenedByEmployee == null ? null : x.OpenedByEmployee.FullName, x.OpenedByEmployeeId, x.OpenedAt, x.BusinessDate,
                x.OpeningFloat, x.OpeningNotes, x.Status, x.ClosedAt, x.ClosedById, x.ExpectedCash, x.CountedCash, x.Variance,
                x.ClosingNotes, x.ForceCloseReason, x.Version,
            })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        var isMine = s is not null && currentUser.EmployeeId is { } me && s.OpenedByEmployeeId == me;
        if (s is null || (!isMine && !currentUser.HasPermission(Permissions.Sales.RegisterViewAll)))
        {
            return null;
        }

        var names = await userNames.GetAsync(s.ClosedById is null ? [] : [s.ClosedById], cancellationToken).ConfigureAwait(false);
        return new RegisterSessionDetails(
            s.Id, s.CashRegisterId, s.RegisterName, s.WarehouseName, s.OpenedBy, calendar.ToLocalTime(s.OpenedAt), s.BusinessDate,
            s.OpeningFloat, s.OpeningNotes, s.Status, s.ClosedAt is { } closed ? calendar.ToLocalTime(closed) : null,
            s.ClosedById is null ? null : names.GetValueOrDefault(s.ClosedById), s.ExpectedCash, s.CountedCash, s.Variance,
            s.ClosingNotes, s.ForceCloseReason, s.Version, isMine, await CashSummaryForAsync(s.Id, s.OpeningFloat, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>All sessions, newest first, for holders of <c>register.view.all</c> (the controller checks the policy).</summary>
    public async Task<PagedResult<RegisterSessionRow>> ListAsync(RegisterSessionQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var sessions = db.CashRegisterSessions.AsNoTracking();
        if (query.Status is { } status)
        {
            sessions = sessions.Where(s => s.Status == status);
        }

        if (query.From is { } from)
        {
            sessions = sessions.Where(s => s.BusinessDate >= from);
        }

        if (query.To is { } to)
        {
            sessions = sessions.Where(s => s.BusinessDate <= to);
        }

        var page = await sessions.OrderByDescending(s => s.OpenedAt).ThenByDescending(s => s.Id)
            .Select(s => new
            {
                s.Id, RegisterName = s.CashRegister!.Name, OpenedBy = s.OpenedByEmployee == null ? null : s.OpenedByEmployee.FullName,
                s.OpenedAt, s.ClosedAt, s.OpeningFloat, s.ExpectedCash, s.CountedCash, s.Variance, s.Status, ForceClosed = s.ForceCloseReason != null,
            })
            .ToPagedResultAsync(new PageRequest(query.Page, query.PageSize), cancellationToken).ConfigureAwait(false);
        return new PagedResult<RegisterSessionRow>(
            page.Items.Select(s => new RegisterSessionRow(s.Id, s.RegisterName, s.OpenedBy, calendar.ToLocalTime(s.OpenedAt),
                s.ClosedAt is { } closed ? calendar.ToLocalTime(closed) : null, s.OpeningFloat, s.ExpectedCash, s.CountedCash, s.Variance,
                s.Status, s.ForceClosed)).ToList(),
            page.Page, page.PageSize, page.TotalCount);
    }

    /// <summary>What the drawer should hold: float + posted cash received − posted cash paid out through the session.</summary>
    /// <summary>What an open session's drawer should hold now (float + cash in − cash out), or null if it isn't open.</summary>
    public async Task<decimal?> ExpectedCashInOpenSessionAsync(int sessionId, CancellationToken cancellationToken = default)
    {
        var session = await db.CashRegisterSessions.AsNoTracking().Where(s => s.Id == sessionId && s.Status == CashRegisterSessionStatus.Open)
            .Select(s => new { s.OpeningFloat }).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return session is null ? null : (await CashSummaryForAsync(sessionId, session.OpeningFloat, cancellationToken).ConfigureAwait(false)).ExpectedCash;
    }

    private async Task<CashSummary> CashSummaryForAsync(int sessionId, decimal openingFloat, CancellationToken cancellationToken)
    {
        // Summed in memory: SQLite can't SUM decimals.
        var cash = await db.Payments.AsNoTracking()
            .Where(p => p.CashRegisterSessionId == sessionId && p.Status == PaymentStatus.Posted && p.PaymentMethod!.IsCash)
            .Select(p => new { p.Direction, p.Amount }).ToListAsync(cancellationToken).ConfigureAwait(false);
        // Expenses voided after the session closed still came out of the drawer that was counted.
        var closedAt = await db.CashRegisterSessions.AsNoTracking().Where(s => s.Id == sessionId).Select(s => s.ClosedAt).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        var expenses = await db.Expenses.AsNoTracking()
            .Where(e => e.CashRegisterSessionId == sessionId && (e.Status == ExpenseStatus.Posted || (closedAt != null && e.VoidedAt > closedAt)))
            .Select(e => e.Amount).ToListAsync(cancellationToken).ConfigureAwait(false);
        return new CashSummary(openingFloat,
            cash.Where(p => p.Direction == PaymentDirection.Inbound).Sum(p => p.Amount),
            cash.Where(p => p.Direction == PaymentDirection.Outbound).Sum(p => p.Amount),
            expenses.Sum());
    }

    private async Task<Error?> ConflictAsync(int registerId, int employeeId, string registerName, CancellationToken cancellationToken)
    {
        var mine = await db.CashRegisterSessions.AsNoTracking()
            .Where(s => s.OpenedByEmployeeId == employeeId && s.Status == CashRegisterSessionStatus.Open)
            .Select(s => s.CashRegister!.Name).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (mine is not null)
        {
            return new Error("register.already_open", $"You already have {mine} open. Close it before opening another register.");
        }

        var busy = await db.CashRegisterSessions.AsNoTracking()
            .Where(s => s.CashRegisterId == registerId && s.Status == CashRegisterSessionStatus.Open)
            .Select(s => new { s.OpenedAt, Name = s.OpenedByEmployee == null ? "someone" : s.OpenedByEmployee.FullName })
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return busy is null
            ? null
            : new Error("register.busy", $"{registerName} is in use by {busy.Name} since {calendar.ToLocalTime(busy.OpenedAt):h:mm tt}. Choose another register.");
    }

    private static Error? AmountError(decimal amount, string what) =>
        amount < 0m ? new Error("register.amount", $"The {what} can't be negative.")
        : decimal.Round(amount, 2) != amount ? new Error("register.amount", $"Enter the {what} in taka and paisa.")
        : amount > MaxCashAmount ? new Error("register.amount", $"The {what} looks too large. Check the figure.")
        : null;

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static Result<int> Fail(string code, string message) => Result<int>.Fail(code, message);
}
