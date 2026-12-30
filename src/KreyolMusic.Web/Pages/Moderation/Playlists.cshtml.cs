using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Playlists;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Moderation;

/// <summary>/{lang}/moderation/playlists: put a shared playlist on the public Playlists page, or take it down.</summary>
[Authorize]
public sealed class PlaylistsModel(IPlaylistStore playlists, IFanStore fans, CurrentFan current, TimeProvider time) : SitePageModel
{
    [BindProperty(SupportsGet = true, Name = "review")] public string Review { get; set; } = PlaylistRules.New;

    public IReadOnlyList<Playlist> Items { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var me = await current.GetAsync(ct);
        if (me is null || !me.CanModerate) return Forbid();
        if (!PlaylistRules.IsReview(Review)) Review = PlaylistRules.New;
        Items = await playlists.ForModerationAsync(Review, 500, ct);
        Meta = new PageMeta { Title = T("playlists.title") + " | Kreyol Music", CanonicalPath = SiteUrls.PlaylistModeration(Lang), NoIndex = true };
        return Page();
    }

    public async Task<IActionResult> OnPostSetAsync(long id, string? to, string? tab, CancellationToken ct)
    {
        var me = await current.GetAsync(ct);
        if (me is null || !me.CanModerate) return Forbid();
        if (!PlaylistRules.IsReview(to)) return BadRequest();
        if (!await playlists.SetReviewAsync(me.MemberId, id, to!, time.GetUtcNow(), ct)) return NotFound();
        await fans.AuditAsync(new AuditEntry($"playlist.{to}", me.MemberId, me.Email, HttpContext.ClientIp(), HttpContext.UserAgent(),
            $"playlist {id}"), time.GetUtcNow(), ct);
        return Redirect($"{SiteUrls.PlaylistModeration(Lang)}?review={(PlaylistRules.IsReview(tab) ? tab : PlaylistRules.New)}");
    }
}
