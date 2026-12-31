using KreyolMusic.Core.Content;
using KreyolMusic.Core.Follow;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace KreyolMusic.Web.Pages.Artists;

/// <summary>Where the Follow button posts: /{lang}/artists/{id}/follow. Redirects back to the profile.
/// Signed-out fans are sent to sign in first and come back here by GET, which returns them to the profile.</summary>
[Authorize]
[EnableRateLimiting("fan-write")]
public sealed class FollowModel(IArtistRepository artists, IFollowRepository follows) : SitePageModel
{
    public const string FlashKey = "artist_flash";

    [BindProperty(SupportsGet = true)] public int Id { get; set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct) =>
        await ProfilePathAsync(ct) is { } path ? Redirect(path + "#follow") : NotFound();

    public async Task<IActionResult> OnPostAsync(bool follow, string? back, CancellationToken ct)
    {
        if (await ProfilePathAsync(ct) is not { } path) return NotFound();
        if (!await follows.SetAsync(User.MemberId()!.Value, Id, follow, ct))
            TempData[back == "account" ? "site.flash" : FlashKey] = T("artists.followNeedsProfile");
        // The account page has Follow buttons too, and stays open.
        if (back == "account") return Redirect(SiteUrls.Account(Lang) + "#artists");
        return Redirect(path + "#follow");
    }

    private async Task<string?> ProfilePathAsync(CancellationToken ct) =>
        await artists.GetArtistAsync(Id, Lang, ct) is { } a ? SiteUrls.Artist(Lang, a.ArtistId, a.Slug) : null;
}
