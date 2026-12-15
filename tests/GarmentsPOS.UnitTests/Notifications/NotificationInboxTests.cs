using GarmentsPOS.Application.Features.Notifications;
using GarmentsPOS.Domain.Administration;
using GarmentsPOS.UnitTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.UnitTests.Notifications;

public sealed class NotificationInboxTests : IAsyncLifetime
{
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private NotificationInbox Inbox => _host.Scope.ServiceProvider.GetRequiredService<NotificationInbox>();

    private async Task<long> AddAsync(string userId, string title, string? link = null, bool read = false, int minutesAgo = 0)
    {
        var n = new Notification { UserId = userId, Title = title, Message = "Body of " + title, Link = link, IsRead = read, CreatedAt = _host.Clock.UtcNow.AddMinutes(-minutesAgo) };
        _host.Db.Notifications.Add(n);
        await _host.Db.SaveChangesAsync(_ct);
        _host.Db.ChangeTracker.Clear();
        return n.Id;
    }

    [Fact]
    public async Task The_summary_shows_only_my_notifications_newest_first()
    {
        _host.User.UserId = "me";
        await AddAsync("me", "Old", minutesAgo: 30, read: true);
        await AddAsync("me", "New", minutesAgo: 1);
        await AddAsync("someone-else", "Not mine");

        var summary = await Inbox.SummaryAsync(_ct);

        Assert.Equal(1, summary.Unread);
        Assert.Equal(["New", "Old"], summary.Latest.Select(n => n.Title));
    }

    [Fact]
    public async Task Opening_marks_read_and_returns_only_safe_links()
    {
        _host.User.UserId = "me";
        var good = await AddAsync("me", "PO", "/Purchasing/Orders/7");
        var evil = await AddAsync("me", "Evil", "https://evil.example/login");
        var none = await AddAsync("me", "Plain");

        Assert.Equal((true, "/Purchasing/Orders/7"), await Inbox.OpenAsync(good, _ct));
        Assert.Equal((true, (string?)null), await Inbox.OpenAsync(evil, _ct));
        Assert.Equal((true, (string?)null), await Inbox.OpenAsync(none, _ct));
        Assert.Equal(0, await Inbox.UnreadCountAsync(_ct));
        Assert.NotNull(await _host.Db.Notifications.Where(n => n.Id == good).Select(n => n.ReadAt).SingleAsync(_ct));
    }

    [Theory]
    [InlineData("/Purchasing/Orders/1", true)]
    [InlineData("//evil.example/x", false)]
    [InlineData("/\\evil.example", false)]
    [InlineData("https://evil.example", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("/", false)]
    [InlineData(null, false)]
    public void Only_app_relative_links_are_followed(string? link, bool safe) => Assert.Equal(safe, NotificationInbox.SafeLink(link) is not null);

    [Fact]
    public async Task Nobody_can_open_or_mark_someone_elses_notification()
    {
        var theirs = await AddAsync("someone-else", "Private");
        _host.User.UserId = "me";

        Assert.False((await Inbox.OpenAsync(theirs, _ct)).Found);
        Assert.False(await Inbox.MarkReadAsync(theirs, _ct));
        Assert.False(await _host.Db.Notifications.Where(n => n.Id == theirs).Select(n => n.IsRead).SingleAsync(_ct));
    }

    [Fact]
    public async Task Mark_all_read_touches_only_my_unread_notifications()
    {
        _host.User.UserId = "me";
        await AddAsync("me", "A");
        await AddAsync("me", "B");
        await AddAsync("me", "C", read: true);
        var theirs = await AddAsync("someone-else", "D");

        Assert.Equal(2, await Inbox.MarkAllReadAsync(_ct));
        Assert.Equal(0, await Inbox.UnreadCountAsync(_ct));
        Assert.False(await _host.Db.Notifications.Where(n => n.Id == theirs).Select(n => n.IsRead).SingleAsync(_ct));
    }

    [Fact]
    public async Task The_list_pages_and_filters_unread()
    {
        _host.User.UserId = "me";
        for (var i = 0; i < 3; i++)
        {
            await AddAsync("me", "Unread " + i, minutesAgo: i);
        }

        await AddAsync("me", "Read", read: true, minutesAgo: 10);

        Assert.Equal(4, (await Inbox.ListAsync(unreadOnly: false, page: null, _ct)).TotalCount);
        var unread = await Inbox.ListAsync(unreadOnly: true, page: null, _ct);
        Assert.Equal(["Unread 0", "Unread 1", "Unread 2"], unread.Items.Select(n => n.Title));
    }

    [Fact]
    public async Task A_signed_out_caller_sees_nothing()
    {
        await AddAsync("someone", "X");
        _host.User.UserId = null;

        Assert.Equal(0, (await Inbox.SummaryAsync(_ct)).Unread);
        Assert.Equal(0, await Inbox.MarkAllReadAsync(_ct));
    }
}
