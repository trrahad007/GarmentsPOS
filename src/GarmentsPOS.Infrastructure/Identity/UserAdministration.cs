using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Common.Validation;
using GarmentsPOS.Application.Features.Accounts;
using GarmentsPOS.Application.Features.People;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Administration;
using GarmentsPOS.Domain.People;
using GarmentsPOS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Infrastructure.Identity;

/// <inheritdoc cref="IUserAdministration"/>
public sealed class UserAdministration(
    AppDbContext db,
    UserManager<ApplicationUser> userManager,
    ICurrentUser currentUser,
    IRequestContext request,
    IBusinessCalendar calendar,
    IClock clock) : IUserAdministration
{
    private static readonly Error NotFound = new("user.not_found", "That login no longer exists.");
    private static readonly Error NotAllowed = new("user.not_allowed", "You don't have permission to manage logins.");
    private static readonly Error Stale = new("user.stale", "Someone else changed this login while you were looking at it. Check the details and try again.");

    private bool CanView => currentUser.HasPermission(Permissions.Administration.UsersView) || CanManage;

    private bool CanManage => currentUser.HasPermission(Permissions.Administration.UsersManage);

    public async Task<PagedResult<UserRow>> ListAsync(UserQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!CanView)
        {
            return new PagedResult<UserRow>([], 1, PageRequest.DefaultPageSize, 0);
        }

        var users = db.Users.AsNoTracking();
        var search = query.Search?.Trim();
        if (!string.IsNullOrEmpty(search))
        {
            users = users.Where(u => u.UserName!.Contains(search) || u.FullName.Contains(search) || (u.Email != null && u.Email.Contains(search)));
        }

        if (!string.IsNullOrWhiteSpace(query.Role))
        {
            var roleId = await db.Roles.Where(r => r.Name == query.Role).Select(r => r.Id).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
            users = users.Where(u => db.UserRoles.Any(ur => ur.UserId == u.Id && ur.RoleId == roleId));
        }

        users = query.Status switch
        {
            ActiveFilter.Active => users.Where(u => u.IsActive),
            ActiveFilter.Inactive => users.Where(u => !u.IsActive),
            _ => users,
        };

        var now = clock.UtcNow;
        var page = await users.OrderBy(u => u.FullName).ThenBy(u => u.UserName)
            .Select(u => new
            {
                u.Id, u.UserName, u.FullName, u.Email, u.IsActive, u.LockoutEnd, u.LastLoginAt,
                Role = db.UserRoles.Where(ur => ur.UserId == u.Id).Join(db.Roles, ur => ur.RoleId, r => r.Id, (ur, r) => r.Name).FirstOrDefault(),
                Employee = u.Employee == null ? null : u.Employee.FullName + " (" + u.Employee.EmployeeCode + ")",
                Supplier = u.Supplier == null ? null : u.Supplier.SupplierName + " (" + u.Supplier.SupplierCode + ")",
            })
            .ToPagedResultAsync(new PageRequest(query.Page, query.PageSize), cancellationToken).ConfigureAwait(false);

        return new PagedResult<UserRow>(
            page.Items.Select(u => new UserRow(u.Id, u.UserName!, u.FullName, u.Email, u.Role, u.IsActive, u.LockoutEnd > now,
                u.Employee ?? u.Supplier, u.LastLoginAt is { } at ? calendar.ToLocalTime(at) : null)).ToList(),
            page.Page, page.PageSize, page.TotalCount);
    }

    public async Task<UserDetails?> GetAsync(string id, CancellationToken cancellationToken = default)
    {
        if (!CanView)
        {
            return null;
        }

        var u = await db.Users.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new
            {
                x.Id, x.UserName, x.FullName, x.Email, x.IsActive, x.MustChangePassword, x.LockoutEnd, x.EmployeeId, x.SupplierId,
                x.LastLoginAt, x.CreatedAt, x.ConcurrencyStamp,
                EmployeeName = x.Employee == null ? null : x.Employee.FullName + " (" + x.Employee.EmployeeCode + ")",
                SupplierName = x.Supplier == null ? null : x.Supplier.SupplierName + " (" + x.Supplier.SupplierCode + ")",
                Role = db.UserRoles.Where(ur => ur.UserId == x.Id).Join(db.Roles, ur => ur.RoleId, r => r.Id, (ur, r) => r.Name).FirstOrDefault(),
            })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return u is null
            ? null
            : new UserDetails(u.Id, u.UserName!, u.FullName, u.Email, u.Role, u.IsActive, u.MustChangePassword, u.LockoutEnd > clock.UtcNow,
                u.EmployeeId, u.EmployeeName, u.SupplierId, u.SupplierName, u.LastLoginAt is { } at ? calendar.ToLocalTime(at) : null,
                calendar.ToLocalTime(u.CreatedAt), u.ConcurrencyStamp ?? string.Empty, u.Id == currentUser.UserId);
    }

    public async Task<UserFormOptions> OptionsAsync(string? forUserId, CancellationToken cancellationToken = default)
    {
        if (!CanManage)
        {
            return new UserFormOptions([], []);
        }

        var linked = await db.Users.AsNoTracking().Where(u => u.EmployeeId != null && u.Id != forUserId).Select(u => u.EmployeeId!.Value)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var employees = await db.Employees.AsNoTracking()
            .Where(e => !linked.Contains(e.Id) && (e.EmploymentStatus == EmploymentStatus.Active || e.EmploymentStatus == EmploymentStatus.OnLeave))
            .OrderBy(e => e.FullName).Select(e => new LinkOption(e.Id, e.FullName, e.EmployeeCode))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var suppliers = await db.Suppliers.AsNoTracking().Where(s => s.IsActive)
            .OrderBy(s => s.SupplierName).Select(s => new LinkOption(s.Id, s.SupplierName, s.SupplierCode))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return new UserFormOptions(employees, suppliers);
    }

    public async Task<Result<string>> CreateAsync(NewUserInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!CanManage)
        {
            return Result<string>.Fail(NotAllowed);
        }

        var userName = input.UserName?.Trim() ?? string.Empty;
        if (userName.Length < UserLimits.UserNameMinLength || userName.Length > UserLimits.UserNameMaxLength
            || !userName.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-'))
        {
            return Result<string>.Fail("user.username",
                $"Use {UserLimits.UserNameMinLength}–{UserLimits.UserNameMaxLength} letters, digits, dots, hyphens or underscores for the user name.");
        }

        var details = await ValidateAsync(null, input.FullName, input.Email, input.Role, input.EmployeeId, input.SupplierId, cancellationToken).ConfigureAwait(false);
        if (details.IsFailure)
        {
            return Result<string>.Fail(details.Errors);
        }

        var (fullName, email, role, employeeId, supplierId) = details.Value;
        var user = new ApplicationUser
        {
            UserName = userName, FullName = fullName, Email = email, EmployeeId = employeeId, SupplierId = supplierId,
            IsActive = true, MustChangePassword = true,
        };

        var passwordCheck = await CheckPasswordAsync(user, input.TemporaryPassword).ConfigureAwait(false);
        if (passwordCheck.IsFailure)
        {
            return Result<string>.Fail(passwordCheck.Errors);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var created = await userManager.CreateAsync(user, input.TemporaryPassword).ConfigureAwait(false);
        if (!created.Succeeded)
        {
            return Result<string>.Fail(IdentityErrors(created));
        }

        var added = await userManager.AddToRoleAsync(user, role).ConfigureAwait(false);
        if (!added.Succeeded)
        {
            return Result<string>.Fail(IdentityErrors(added));
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return Result<string>.Success(user.Id);
    }

    public async Task<Result> UpdateAsync(string id, EditUserInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!CanManage)
        {
            return Result.Fail(NotAllowed);
        }

        var user = await userManager.FindByIdAsync(id).ConfigureAwait(false);
        if (user is null)
        {
            return Result.Fail(NotFound);
        }

        if (!string.Equals(user.ConcurrencyStamp, input.ConcurrencyStamp, StringComparison.Ordinal))
        {
            return Result.Fail(Stale);
        }

        var details = await ValidateAsync(id, input.FullName, input.Email, input.Role, input.EmployeeId, input.SupplierId, cancellationToken).ConfigureAwait(false);
        if (details.IsFailure)
        {
            return Result.Fail(details.Errors);
        }

        var (fullName, email, role, employeeId, supplierId) = details.Value;
        var currentRoles = await userManager.GetRolesAsync(user).ConfigureAwait(false);
        var roleChanges = !(currentRoles.Count == 1 && currentRoles[0] == role);
        if (roleChanges)
        {
            if (user.Id == currentUser.UserId)
            {
                return Result.Fail("user.own_role", "You can't change your own role. Ask another administrator.");
            }

            if (currentRoles.Contains(Roles.Admin) && user.IsActive && await IsLastActiveAdminAsync(user.Id, cancellationToken).ConfigureAwait(false))
            {
                return Result.Fail("user.last_admin", "This is the only active administrator. Make another login an administrator first.");
            }
        }

        var linkChanges = user.EmployeeId != employeeId || user.SupplierId != supplierId;
        user.FullName = fullName;
        user.Email = email;
        user.EmployeeId = employeeId;
        user.SupplierId = supplierId;

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var updated = await userManager.UpdateAsync(user).ConfigureAwait(false);
        if (!updated.Succeeded)
        {
            return Result.Fail(IdentityErrors(updated));
        }

        if (roleChanges)
        {
            if (currentRoles.Count > 0)
            {
                var removed = await userManager.RemoveFromRolesAsync(user, currentRoles).ConfigureAwait(false);
                if (!removed.Succeeded)
                {
                    return Result.Fail(IdentityErrors(removed));
                }
            }

            var added = await userManager.AddToRoleAsync(user, role).ConfigureAwait(false);
            if (!added.Succeeded)
            {
                return Result.Fail(IdentityErrors(added));
            }
        }

        if (roleChanges || linkChanges)
        {
            await userManager.UpdateSecurityStampAsync(user).ConfigureAwait(false); // permissions and links are in the cookie
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    public async Task<Result> SetActiveAsync(string id, bool active, string concurrencyStamp, CancellationToken cancellationToken = default)
    {
        if (!CanManage)
        {
            return Result.Fail(NotAllowed);
        }

        var user = await userManager.FindByIdAsync(id).ConfigureAwait(false);
        if (user is null)
        {
            return Result.Fail(NotFound);
        }

        if (!string.Equals(user.ConcurrencyStamp, concurrencyStamp, StringComparison.Ordinal))
        {
            return Result.Fail(Stale);
        }

        if (!active)
        {
            if (user.Id == currentUser.UserId)
            {
                return Result.Fail("user.own_account", "You can't deactivate your own login.");
            }

            if (await userManager.IsInRoleAsync(user, Roles.Admin).ConfigureAwait(false) && await IsLastActiveAdminAsync(user.Id, cancellationToken).ConfigureAwait(false))
            {
                return Result.Fail("user.last_admin", "This is the only active administrator, so it can't be deactivated.");
            }
        }

        user.IsActive = active;
        var updated = await userManager.UpdateAsync(user).ConfigureAwait(false);
        if (!updated.Succeeded)
        {
            return Result.Fail(IdentityErrors(updated));
        }

        await userManager.UpdateSecurityStampAsync(user).ConfigureAwait(false);
        return Result.Success();
    }

    public async Task<Result> ResetPasswordAsync(string id, string temporaryPassword, string concurrencyStamp, CancellationToken cancellationToken = default)
    {
        if (!CanManage)
        {
            return Result.Fail(NotAllowed);
        }

        var user = await userManager.FindByIdAsync(id).ConfigureAwait(false);
        if (user is null)
        {
            return Result.Fail(NotFound);
        }

        if (!string.Equals(user.ConcurrencyStamp, concurrencyStamp, StringComparison.Ordinal))
        {
            return Result.Fail(Stale);
        }

        if (user.Id == currentUser.UserId)
        {
            return Result.Fail("user.own_password", "Change your own password from your profile menu instead.");
        }

        var check = await CheckPasswordAsync(user, temporaryPassword).ConfigureAwait(false);
        if (check.IsFailure)
        {
            return check;
        }

        // One update: the hash, the must-change flag, a new security stamp (ends open sessions) and the lockout cleared.
        user.PasswordHash = userManager.PasswordHasher.HashPassword(user, temporaryPassword);
        user.MustChangePassword = true;
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        user.LockoutEnd = null;
        user.AccessFailedCount = 0;
        db.UserActivityLogs.Add(new UserActivityLog
        {
            UserId = user.Id, UserName = user.UserName, Activity = UserActivity.PasswordReset, CreatedAt = clock.UtcNow,
            IpAddress = request.IpAddress, UserAgent = request.UserAgent,
        });
        var updated = await userManager.UpdateAsync(user).ConfigureAwait(false);
        return updated.Succeeded ? Result.Success() : Result.Fail(IdentityErrors(updated));
    }

    public async Task<Result> UnlockAsync(string id, CancellationToken cancellationToken = default)
    {
        if (!CanManage)
        {
            return Result.Fail(NotAllowed);
        }

        var user = await userManager.FindByIdAsync(id).ConfigureAwait(false);
        if (user is null)
        {
            return Result.Fail(NotFound);
        }

        await userManager.SetLockoutEndDateAsync(user, null).ConfigureAwait(false);
        await userManager.ResetAccessFailedCountAsync(user).ConfigureAwait(false);
        return Result.Success();
    }

    private async Task<Result<(string FullName, string Email, string Role, int? EmployeeId, int? SupplierId)>> ValidateAsync(
        string? userId, string? fullName, string? email, string? role, int? employeeId, int? supplierId, CancellationToken cancellationToken)
    {
        var name = fullName?.Trim() ?? string.Empty;
        if (name.Length is 0 or > UserLimits.FullNameLength)
        {
            return Fail("user.name", name.Length == 0 ? "Enter the person's full name." : $"Use {UserLimits.FullNameLength} characters or fewer for the name.");
        }

        var cleanEmail = email?.Trim().ToLowerInvariant() ?? string.Empty;
        if (cleanEmail.Length is 0 or > UserLimits.EmailLength || !ContactFormat.IsValidEmail(cleanEmail))
        {
            return Fail("user.email", "Enter a valid email address, e.g. name@example.com.");
        }

        if (role is null || !Roles.All.Contains(role))
        {
            return Fail("user.role", "Choose a role.");
        }

        if (role == Roles.Supplier)
        {
            if (supplierId is not { } sid)
            {
                return Fail("user.supplier", "Choose the supplier this portal login belongs to.");
            }

            if (!await db.Suppliers.AnyAsync(s => s.Id == sid && s.IsActive, cancellationToken).ConfigureAwait(false))
            {
                return Fail("user.supplier", "That supplier is inactive or no longer exists.");
            }

            return Result<(string, string, string, int?, int?)>.Success((name, cleanEmail, role, null, sid));
        }

        if (employeeId is not { } eid)
        {
            return role == Roles.Admin
                ? Result<(string, string, string, int?, int?)>.Success((name, cleanEmail, role, null, null))
                : Fail("user.employee", "Choose the employee this login belongs to. Sales, inventory and manager logins record who did what.");
        }

        var employee = await db.Employees.AsNoTracking().Where(e => e.Id == eid).Select(e => new { e.EmploymentStatus }).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (employee is null || !EmploymentStatuses.CanSignIn(employee.EmploymentStatus))
        {
            return Fail("user.employee", "That employee has left or no longer exists.");
        }

        if (await db.Users.AnyAsync(u => u.EmployeeId == eid && u.Id != userId, cancellationToken).ConfigureAwait(false))
        {
            return Fail("user.employee_taken", "That employee already has a login. Each employee has one login.");
        }

        return Result<(string, string, string, int?, int?)>.Success((name, cleanEmail, role, eid, null));

        static Result<(string, string, string, int?, int?)> Fail(string code, string message) => Result<(string, string, string, int?, int?)>.Fail(code, message);
    }

    private async Task<Result> CheckPasswordAsync(ApplicationUser user, string? password)
    {
        if (string.IsNullOrEmpty(password))
        {
            return Result.Fail("user.password", "Enter a temporary password.");
        }

        var errors = new List<IdentityError>();
        foreach (var validator in userManager.PasswordValidators)
        {
            var result = await validator.ValidateAsync(userManager, user, password).ConfigureAwait(false);
            errors.AddRange(result.Errors);
        }

        return errors.Count == 0 ? Result.Success() : Result.Fail(errors.Select(e => new Error($"user.{e.Code}", e.Description)));
    }

    private async Task<bool> IsLastActiveAdminAsync(string exceptUserId, CancellationToken cancellationToken)
    {
        var adminRoleId = await db.Roles.Where(r => r.Name == Roles.Admin).Select(r => r.Id).SingleAsync(cancellationToken).ConfigureAwait(false);
        return !await db.Users.AnyAsync(u => u.Id != exceptUserId && u.IsActive && db.UserRoles.Any(ur => ur.UserId == u.Id && ur.RoleId == adminRoleId), cancellationToken)
            .ConfigureAwait(false);
    }

    private static IEnumerable<Error> IdentityErrors(IdentityResult result) =>
        result.Errors.Select(e => new Error($"user.{e.Code}", e.Code switch
        {
            nameof(IdentityErrorDescriber.DuplicateUserName) => "That user name is already taken.",
            nameof(IdentityErrorDescriber.DuplicateEmail) => "Another login already uses that email address.",
            _ => e.Description,
        }));
}
