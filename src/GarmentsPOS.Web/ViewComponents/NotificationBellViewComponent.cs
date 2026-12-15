using GarmentsPOS.Application.Features.Notifications;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.ViewComponents;

/// <summary>The top-bar bell: unread count and the latest few notifications for the signed-in user.</summary>
public sealed class NotificationBellViewComponent(NotificationInbox inbox) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync() => View(await inbox.SummaryAsync(HttpContext.RequestAborted));
}
