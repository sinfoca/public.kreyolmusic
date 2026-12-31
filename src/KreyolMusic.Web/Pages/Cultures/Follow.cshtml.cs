using KreyolMusic.Core.Follow;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace KreyolMusic.Web.Pages.Cultures;

/// <summary>Where a culture's Follow button posts: /{siteId}/{lang}/follow. Works like an artist's: signed-out fans sign in
/// first and come back here by GET, which returns them to the culture.</summary>
[Authorize]
[EnableRateLimiting("fan-write")]
public sealed class FollowModel(SiteRegistry sites, IFollowRepository follows, TimeProvider time) : SitePageModel
{
    [BindProperty(SupportsGet = true)] public int SiteId { get; set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct) =>
        await sites.FindAsync(SiteId, ct) is null ? NotFound() : Redirect(SiteUrls.CultureHome(SiteId, Lang) + "#follow");

    public async Task<IActionResult> OnPostAsync(bool follow, string? back, CancellationToken ct)
    {
        if (await sites.FindAsync(SiteId, ct) is null) return NotFound();
        if (!await follows.SetCultureAsync(User.MemberId()!.Value, SiteId, follow, time.GetUtcNow(), ct))
            TempData["site.flash"] = T("artists.followNeedsProfile");
        // The account page has Follow buttons too, and stays open.
        if (back == "account") return Redirect(SiteUrls.Account(Lang) + "#cultures");
        return Redirect(SiteUrls.CultureHome(SiteId, Lang) + "#follow");
    }
}
