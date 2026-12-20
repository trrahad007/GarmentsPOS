using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Finance;
using GarmentsPOS.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.Administration;

/// <summary>
/// Payment methods and cash registers (SYS-03b), permission <c>settings.business</c>. Neither is ever deleted
/// (payments and register sessions refer to them): they are switched off. Codes are fixed once created; new methods
/// are never cash (the seeded cash method is the drawer's); the cash method can't be switched off; internal methods
/// (exchange credit) are not shown or edited. A register with an open session keeps its warehouse and stays on.
/// </summary>
public sealed class TillSetupService(IApplicationDbContext db, ICurrentUser currentUser)
{
    private static readonly Error NotAllowed = new("till.not_allowed", "You don't have permission to change payment methods or registers.");

    private bool CanManage => currentUser.HasPermission(Permissions.Administration.SettingsBusiness);

    public async Task<IReadOnlyList<PaymentMethodRow>> PaymentMethodsAsync(CancellationToken cancellationToken = default)
    {
        if (!CanManage)
        {
            return [];
        }

        return await db.PaymentMethods.AsNoTracking().Where(m => !m.IsInternal)
            .OrderBy(m => m.SortOrder).ThenBy(m => m.Name)
            .Select(m => new PaymentMethodRow(m.Id, m.Name, m.Code, m.IsCash, m.RequiresReference, m.IsActive, m.SortOrder,
                db.Payments.Count(p => p.PaymentMethodId == m.Id)))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<PaymentMethodRow?> PaymentMethodAsync(int id, CancellationToken cancellationToken = default) =>
        (await PaymentMethodsAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(m => m.Id == id);

    public async Task<Result<int>> SavePaymentMethodAsync(int? id, PaymentMethodInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!CanManage)
        {
            return Result<int>.Fail(NotAllowed);
        }

        PaymentMethod? method = null;
        if (id is { } existingId)
        {
            method = await db.PaymentMethods.SingleOrDefaultAsync(m => m.Id == existingId && !m.IsInternal, cancellationToken).ConfigureAwait(false);
            if (method is null)
            {
                return Result<int>.Fail("till.method_not_found", "That payment method no longer exists.");
            }
        }

        var name = input.Name?.Trim() ?? string.Empty;
        if (name.Length is 0 or > PaymentMethod.NameLength)
        {
            return Result<int>.Fail("till.method_name", $"Enter a name of up to {PaymentMethod.NameLength} characters, e.g. bKash.");
        }

        if (input.SortOrder is < 0 or > 999)
        {
            return Result<int>.Fail("till.sort", "Use a position from 0 to 999.");
        }

        var lower = name.ToLowerInvariant();
        if (await db.PaymentMethods.AnyAsync(m => m.Name.ToLower() == lower && m.Id != id, cancellationToken).ConfigureAwait(false))
        {
            return Result<int>.Fail("till.method_name_taken", $"There is already a payment method called “{name}”.");
        }

        if (method is null)
        {
            var code = input.Code?.Trim().ToUpperInvariant() ?? string.Empty;
            if (code.Length is < 2 or > PaymentMethod.CodeLength || !code.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '-' or '_'))
            {
                return Result<int>.Fail("till.method_code", $"Use 2–{PaymentMethod.CodeLength} capital letters, digits, hyphens or underscores for the code, e.g. BKASH.");
            }

            if (await db.PaymentMethods.AnyAsync(m => m.Code == code, cancellationToken).ConfigureAwait(false))
            {
                return Result<int>.Fail("till.method_code_taken", $"The code {code} is already used.");
            }

            method = new PaymentMethod { Name = name, Code = code, IsCash = false };
            db.PaymentMethods.Add(method);
        }
        else if (method.IsCash && !input.IsActive)
        {
            return Result<int>.Fail("till.cash_needed", "The cash method can't be switched off: the till needs it for cash sales, change and the drawer count.");
        }

        method.Name = name;
        method.RequiresReference = input.RequiresReference;
        method.IsActive = input.IsActive;
        method.SortOrder = input.SortOrder;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result<int>.Success(method.Id);
    }

    public async Task<IReadOnlyList<RegisterRow>> RegistersAsync(CancellationToken cancellationToken = default)
    {
        if (!CanManage)
        {
            return [];
        }

        return await db.CashRegisters.AsNoTracking().OrderBy(r => r.Name)
            .Select(r => new RegisterRow(r.Id, r.Name, r.WarehouseId, r.Warehouse!.Name, r.IsActive,
                db.CashRegisterSessions.Any(s => s.CashRegisterId == r.Id && s.Status == CashRegisterSessionStatus.Open)))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<RegisterRow?> RegisterAsync(int id, CancellationToken cancellationToken = default) =>
        (await RegistersAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(r => r.Id == id);

    /// <summary>Active sellable warehouses a register can sell from.</summary>
    public async Task<IReadOnlyList<WarehouseOption>> SellableWarehousesAsync(CancellationToken cancellationToken = default) =>
        await db.Warehouses.AsNoTracking().Where(w => w.IsActive && w.IsSellable).OrderBy(w => w.Name)
            .Select(w => new WarehouseOption(w.Id, w.Name)).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<Result<int>> SaveRegisterAsync(int? id, RegisterInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!CanManage)
        {
            return Result<int>.Fail(NotAllowed);
        }

        CashRegister? register = null;
        if (id is { } existingId)
        {
            register = await db.CashRegisters.SingleOrDefaultAsync(r => r.Id == existingId, cancellationToken).ConfigureAwait(false);
            if (register is null)
            {
                return Result<int>.Fail("till.register_not_found", "That register no longer exists.");
            }
        }

        var name = input.Name?.Trim() ?? string.Empty;
        if (name.Length is 0 or > CashRegister.NameLength)
        {
            return Result<int>.Fail("till.register_name", $"Enter a name of up to {CashRegister.NameLength} characters, e.g. Counter 3.");
        }

        var lower = name.ToLowerInvariant();
        if (await db.CashRegisters.AnyAsync(r => r.Name.ToLower() == lower && r.Id != id, cancellationToken).ConfigureAwait(false))
        {
            return Result<int>.Fail("till.register_name_taken", $"There is already a register called “{name}”.");
        }

        if (input.WarehouseId is not { } warehouseId
            || !await db.Warehouses.AnyAsync(w => w.Id == warehouseId && w.IsActive && w.IsSellable, cancellationToken).ConfigureAwait(false))
        {
            return Result<int>.Fail("till.register_warehouse", "Choose an active warehouse that sells to customers.");
        }

        if (register is not null && (register.WarehouseId != warehouseId || !input.IsActive)
            && await db.CashRegisterSessions.AnyAsync(s => s.CashRegisterId == register.Id && s.Status == CashRegisterSessionStatus.Open, cancellationToken).ConfigureAwait(false))
        {
            return Result<int>.Fail("till.register_open", "This register is open. Close its session before switching it off or moving it to another warehouse.");
        }

        if (register is null)
        {
            register = new CashRegister { Name = name };
            db.CashRegisters.Add(register);
        }

        register.Name = name;
        register.WarehouseId = warehouseId;
        register.IsActive = input.IsActive;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result<int>.Success(register.Id);
    }
}
