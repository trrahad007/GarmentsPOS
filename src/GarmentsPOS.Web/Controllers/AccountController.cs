using GarmentsPOS.Application.Features.Accounts;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Web.Extensions;
using GarmentsPOS.Web.Security;
using GarmentsPOS.Web.ViewModels.Account;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace GarmentsPOS.Web.Controllers;

public sealed class AccountController(IAccountService accounts) : Controller
{
    [HttpGet]
    [AllowAnonymous]
    public IActionResult Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return LocalRedirect(SafeReturnUrl(returnUrl));
        }

        return View(new LoginViewModel { ReturnUrl = returnUrl });
    }

    [HttpPost]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitingSetup.LoginPolicy)]
    public async Task<IActionResult> Login(LoginViewModel model, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var outcome = await accounts.SignInAsync(model.Login, model.Password, cancellationToken);
        switch (outcome)
        {
            case SignInOutcome.Succeeded:
                return LocalRedirect(SafeReturnUrl(model.ReturnUrl));

            case SignInOutcome.MustChangePassword:
                return RedirectToAction(nameof(ChangePassword), new { returnUrl = model.ReturnUrl });

            case SignInOutcome.LockedOut:
                ModelState.AddModelError(string.Empty, "This account is locked after too many failed attempts. Try again in 15 minutes, or ask an administrator to unlock it.");
                break;

            case SignInOutcome.Deactivated:
                ModelState.AddModelError(string.Empty, "This account has been deactivated. Ask an administrator to reactivate it.");
                break;

            default:
                ModelState.AddModelError(string.Empty, "The username or password is incorrect.");
                break;
        }

        model.Password = string.Empty;
        return View(model);
    }

    [HttpPost]
    [Authorize]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        await accounts.SignOutAsync(cancellationToken);
        return RedirectToAction(nameof(Login));
    }

    [HttpGet]
    [Authorize]
    public IActionResult ChangePassword(string? returnUrl = null) =>
        View(new ChangePasswordViewModel { ReturnUrl = returnUrl, IsRequired = IsPasswordChangeRequired() });

    [HttpPost]
    [Authorize]
    public async Task<IActionResult> ChangePassword(ChangePasswordViewModel model, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        model.IsRequired = IsPasswordChangeRequired();
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var result = await accounts.ChangePasswordAsync(model.CurrentPassword, model.NewPassword, cancellationToken);
        if (result.IsFailure)
        {
            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(string.Empty, error.Message);
            }

            return View(model);
        }

        this.ToastSuccess("Your password has been changed.");
        return LocalRedirect(SafeReturnUrl(model.ReturnUrl));
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult AccessDenied() => View();

    private bool IsPasswordChangeRequired() =>
        User.HasClaim(AppClaimTypes.MustChangePassword, "true");

    /// <summary>Only same-site paths are followed, to prevent open redirects.</summary>
    private string SafeReturnUrl(string? returnUrl) =>
        !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : "/";
}
