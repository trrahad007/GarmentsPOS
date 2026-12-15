using GarmentsPOS.Application.Features.Notifications;
using GarmentsPOS.Web.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Controllers;

/// <summary>
/// The signed-in user's own notifications. Every signed-in role has some, so actions need only a signed-in user;
/// <see cref="NotificationInbox"/> limits every query to that user (someone else's id is a 404).
/// </summary>
[Route("Notifications")]
[Authorize]
public sealed class NotificationsController(NotificationInbox inbox) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(bool unread, int? page, CancellationToken cancellationToken)
    {
        ViewData["UnreadOnly"] = unread;
        ViewData["UnreadCount"] = await inbox.UnreadCountAsync(cancellationToken);
        return View(await inbox.ListAsync(unread, page, cancellationToken));
    }

    /// <summary>Unread count for the bell's periodic refresh.</summary>
    [HttpGet("summary")]
    public async Task<IActionResult> Summary(CancellationToken cancellationToken) =>
        Json(new { unread = await inbox.UnreadCountAsync(cancellationToken) });

    /// <summary>Marks the notification read and goes to what it's about (or back to the list).</summary>
    [HttpPost("{id:long}/open")]
    public async Task<IActionResult> Open(long id, CancellationToken cancellationToken)
    {
        var (found, link) = await inbox.OpenAsync(id, cancellationToken);
        if (!found)
        {
            return NotFound();
        }

        return link is not null && Url.IsLocalUrl(link) ? LocalRedirect(link) : RedirectToAction(nameof(Index));
    }

    [HttpPost("{id:long}/read")]
    public async Task<IActionResult> MarkRead(long id, bool unread, int? page, CancellationToken cancellationToken) =>
        await inbox.MarkReadAsync(id, cancellationToken) ? RedirectToAction(nameof(Index), new { unread, page }) : NotFound();

    [HttpPost("read-all")]
    public async Task<IActionResult> MarkAllRead(CancellationToken cancellationToken)
    {
        var count = await inbox.MarkAllReadAsync(cancellationToken);
        this.ToastSuccess(count == 0 ? "Nothing unread." : count == 1 ? "Marked 1 notification as read." : $"Marked {count} notifications as read.");
        return RedirectToAction(nameof(Index));
    }
}
