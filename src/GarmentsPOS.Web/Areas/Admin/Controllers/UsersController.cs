using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Features.Accounts;
using GarmentsPOS.Application.Features.People;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Web.Areas.Admin.ViewModels;
using GarmentsPOS.Web.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Admin.Controllers;

/// <summary>Login administration (PPL-04). The service re-checks every permission and rule.</summary>
[Area("Admin")]
[Route("Admin/Users")]
public sealed class UsersController(IUserAdministration users) : Controller
{
    [HttpGet("")]
    [Authorize(Policy = Permissions.Administration.UsersView)]
    public async Task<IActionResult> Index(string? q, string? role, ActiveFilter status, int? page, CancellationToken cancellationToken)
    {
        var query = new UserQuery(q, role, status, page);
        return View(new UserListViewModel(await users.ListAsync(query, cancellationToken), query));
    }

    [HttpGet("{id}")]
    [Authorize(Policy = Permissions.Administration.UsersView)]
    public async Task<IActionResult> Details(string id, CancellationToken cancellationToken) =>
        await users.GetAsync(id, cancellationToken) is { } user ? View(new UserDetailsViewModel(user, [])) : NotFound();

    [HttpGet("new")]
    [Authorize(Policy = Permissions.Administration.UsersManage)]
    public async Task<IActionResult> Create(CancellationToken cancellationToken) =>
        View("Form", new UserFormViewModel { Options = await users.OptionsAsync(null, cancellationToken) });

    [HttpPost("new")]
    [Authorize(Policy = Permissions.Administration.UsersManage)]
    public async Task<IActionResult> Create(UserFormViewModel model, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (string.IsNullOrWhiteSpace(model.UserName))
        {
            ModelState.AddModelError(nameof(model.UserName), "Enter a user name.");
        }

        if (!ModelState.IsValid)
        {
            return await FormAsync(model, cancellationToken);
        }

        var result = await users.CreateAsync(model.ToNewInput(), cancellationToken);
        if (result.IsFailure)
        {
            AddErrors(result);
            return await FormAsync(model, cancellationToken);
        }

        this.ToastSuccess($"Login {model.UserName!.Trim()} created. Give them the temporary password; they choose their own at first sign-in.");
        return RedirectToAction(nameof(Details), new { id = result.Value });
    }

    [HttpGet("{id}/edit")]
    [Authorize(Policy = Permissions.Administration.UsersManage)]
    public async Task<IActionResult> Edit(string id, CancellationToken cancellationToken)
    {
        if (await users.GetAsync(id, cancellationToken) is not { } user)
        {
            return NotFound();
        }

        var model = UserFormViewModel.From(user);
        model.Options = await users.OptionsAsync(id, cancellationToken);
        return View("Form", model);
    }

    [HttpPost("{id}/edit")]
    [Authorize(Policy = Permissions.Administration.UsersManage)]
    public async Task<IActionResult> Edit(string id, UserFormViewModel model, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (await users.GetAsync(id, cancellationToken) is not { } current)
        {
            return NotFound();
        }

        model.Id = id;
        model.UserName = current.UserName; // fixed once created
        if (!ModelState.IsValid)
        {
            return await FormAsync(model, cancellationToken);
        }

        var result = await users.UpdateAsync(id, model.ToEditInput(), cancellationToken);
        if (result.IsFailure)
        {
            AddErrors(result);
            return await FormAsync(model, cancellationToken);
        }

        this.ToastSuccess($"Saved changes to {current.UserName}.");
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost("{id}/activate")]
    [Authorize(Policy = Permissions.Administration.UsersManage)]
    public async Task<IActionResult> Activate(string id, string? stamp, CancellationToken cancellationToken) =>
        await AfterAsync(id, await users.SetActiveAsync(id, true, stamp ?? string.Empty, cancellationToken), "Login activated.", cancellationToken);

    [HttpPost("{id}/deactivate")]
    [Authorize(Policy = Permissions.Administration.UsersManage)]
    public async Task<IActionResult> Deactivate(string id, string? stamp, CancellationToken cancellationToken) =>
        await AfterAsync(id, await users.SetActiveAsync(id, false, stamp ?? string.Empty, cancellationToken),
            "Login deactivated. Open sessions end within 5 minutes.", cancellationToken);

    [HttpPost("{id}/reset-password")]
    [Authorize(Policy = Permissions.Administration.UsersManage)]
    public async Task<IActionResult> ResetPassword(string id, string? temporaryPassword, string? stamp, CancellationToken cancellationToken) =>
        await AfterAsync(id, await users.ResetPasswordAsync(id, temporaryPassword ?? string.Empty, stamp ?? string.Empty, cancellationToken),
            "Password reset. Give them the temporary password; they must choose a new one when they sign in.", cancellationToken);

    [HttpPost("{id}/unlock")]
    [Authorize(Policy = Permissions.Administration.UsersManage)]
    public async Task<IActionResult> Unlock(string id, CancellationToken cancellationToken) =>
        await AfterAsync(id, await users.UnlockAsync(id, cancellationToken), "Login unlocked.", cancellationToken);

    /// <summary>Success → back to the details with a toast; an expected failure → the details page with the reason.</summary>
    private async Task<IActionResult> AfterAsync(string id, Result result, string success, CancellationToken cancellationToken)
    {
        if (result.IsSuccess)
        {
            this.ToastSuccess(success);
            return RedirectToAction(nameof(Details), new { id });
        }

        if (result.Errors[0].Code == "user.not_found" || await users.GetAsync(id, cancellationToken) is not { } user)
        {
            return NotFound();
        }

        return View(nameof(Details), new UserDetailsViewModel(user, result.Errors.Select(e => e.Message).ToList()));
    }

    private async Task<IActionResult> FormAsync(UserFormViewModel model, CancellationToken cancellationToken)
    {
        model.Options = await users.OptionsAsync(model.Id, cancellationToken);
        model.TemporaryPassword = null; // never echo a password back
        return View("Form", model);
    }

    private void AddErrors(Result result)
    {
        foreach (var error in result.Errors)
        {
            ModelState.AddModelError(string.Empty, error.Message);
        }
    }
}
