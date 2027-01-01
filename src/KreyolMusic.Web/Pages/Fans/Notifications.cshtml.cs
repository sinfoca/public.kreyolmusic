using KreyolMusic.Core.Routing;
using KreyolMusic.Core.Social;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Fans;

/// <summary>/{lang}/account/notifications: what other fans did, latest first. With a number it marks that line as seen and goes
/// to what it is about; ?handler=panel gives the latest few for the bell. Lines about a thread or playlist are also seen once
/// the fan opens that page (SocialBlockLoader).</summary>
[Authorize]
public sealed class NotificationsModel(IFanConnectionStore store, TimeProvider time) : SitePageModel
{
    private const int PageLimit = 100;
    private const int PanelLimit = 4;

    [BindProperty(SupportsGet = true)] public long? Id { get; set; }
    public IReadOnlyList<Notification> Items { get; private set; } = [];
    public bool HasNew { get; private set; }
    public DateTimeOffset Now { get; } = time.GetUtcNow();
    private Guid Me => User.MemberId()!.Value;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        Items = await store.NotificationsAsync(Me, PageLimit, ct: ct);
        HasNew = Items.Any(n => !n.Seen);
        if (Id is { } id)
        {
            if (Items.FirstOrDefault(n => n.Id == id) is not { } line) return Redirect(SiteUrls.Notifications(Lang));
            await store.MarkSeenAsync(Me, Now, id, ct: ct);
            return Redirect(FanText.Target(Lang, line));
        }
        Meta = new PageMeta { Title = T("notify.title") + " | Kreyol Music", CanonicalPath = SiteUrls.Notifications(Lang), NoIndex = true };
        return Page();
    }

    public async Task<IActionResult> OnGetPanelAsync(CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        HasNew = await store.CountUnseenAsync(Me, ct) > 0;
        Items = await store.NotificationsAsync(Me, PanelLimit, ct: ct);
        return Partial("_NotificationPanel", this);
    }

    /// <summary>Marks everything as seen.</summary>
    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        await store.MarkSeenAsync(Me, Now, ct: ct);
        return Redirect(SiteUrls.Notifications(Lang));
    }
}
