using KreyolMusic.Core.Content;
using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace KreyolMusic.Web.Pages.Events;

/// <summary>Where the "I'm going" buttons post: /{lang}/events/{id}/going. Redirects back to the event.
/// Signed-out fans are sent to sign in first and come back here by GET, which returns them to the event.</summary>
[Authorize]
[EnableRateLimiting("fan-write")]
public sealed class GoingModel(IEventRepository events, IEventGoingStore going, TimeProvider time) : SitePageModel
{
    public const string FlashKey = "going_flash";

    [BindProperty(SupportsGet = true)] public long Id { get; set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct) =>
        await EventPathAsync(ct) is { } path ? Redirect(path + "#going") : NotFound();

    public async Task<IActionResult> OnPostAsync(bool isGoing, bool remind, CancellationToken ct)
    {
        if (await EventPathAsync(ct) is not { } path) return NotFound();
        if (!await going.SetAsync(User.MemberId()!.Value, Id, isGoing, remind, time.GetUtcNow(), ct))
            TempData[FlashKey] = T("going.failed");
        return Redirect(path + "#going");
    }

    private async Task<string?> EventPathAsync(CancellationToken ct) =>
        await events.GetEventAsync(Id, Lang, ct) is { } e ? SiteUrls.Event(Lang, e.EventId, e.SlugFor(Lang)) : null;
}
