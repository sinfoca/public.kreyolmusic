using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Follow;
using KreyolMusic.Core.Routing;
using KreyolMusic.Core.Social;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace KreyolMusic.Web.Pages.Fans;

/// <summary>/{lang}/account/page: what the fan's own page shows to others, and the fans they blocked.</summary>
[Authorize]
[EnableRateLimiting("fan-write")]
public sealed class PageSettingsModel(IFanConnectionStore store, CurrentFan current, IFanStore fans, IFollowRepository follows, SiteRegistry sites,
    TimeProvider time) : SitePageModel
{
    public FanPageSettings Settings { get; private set; } = new();
    public Guid Me { get; private set; }
    public string Name { get; private set; } = "";
    public string? Culture { get; private set; }
    public string Genres { get; private set; } = "";
    public string Artists { get; private set; } = "";
    public IReadOnlyList<BlockedFan> Blocked { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await current.GetAsync(ct) is not { } me) return Redirect(SiteUrls.SignIn(Lang));
        if (me.Status == MemberStatus.Pending) return Redirect(SiteUrls.Join(Lang));
        if (await store.GetPageAsync(me.MemberId, me.MemberId, ct) is not { } page) return NotFound();
        (Me, Name, Settings) = (me.MemberId, page.Name, page.Settings);
        Culture = me.SiteId is { } site ? (await sites.FindAsync(site, ct))?.Name : null;
        Genres = string.Join(", ", page.Genres.Select(Core.Fans.Genres.Name).OfType<string>());
        Artists = string.Join(", ", (await follows.MineAsync(Me, ct)).Select(a => a.Name));
        Blocked = await store.BlockedAsync(Me, ct);
        Meta = new PageMeta { Title = T("fans.set.title") + " | Kreyol Music", CanonicalPath = SiteUrls.AccountPage(Lang), NoIndex = true };
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(bool isOpen, bool canFollow, bool showCulture, bool showGenres, bool showArtists, bool showPlaylists,
        CancellationToken ct)
    {
        if (await current.GetAsync(ct) is not { Status: MemberStatus.Active } me) return Redirect(SiteUrls.Join(Lang));
        await store.SavePageAsync(me.MemberId, new(isOpen, canFollow, showCulture, showGenres, showArtists, showPlaylists), time.GetUtcNow(), ct);
        TempData["site.flash"] = T("fans.set.saved");
        return Redirect(SiteUrls.AccountPage(Lang));
    }
}
