using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Playlists;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Playlists;

/// <summary>/{lang}/account/playlists: the signed-in fan's own playlists.</summary>
[Authorize]
public sealed class MineModel(IPlaylistStore playlists, CurrentFan current) : SitePageModel
{
    public IReadOnlyList<Playlist> Items { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var me = await current.GetAsync(ct);
        if (me is null) return Redirect(SiteUrls.SignIn(Lang));
        if (me.Status == MemberStatus.Pending) return Redirect(SiteUrls.Join(Lang));
        Items = await playlists.MineAsync(me.MemberId, ct: ct);
        Meta = new PageMeta { Title = T("playlists.mine") + " | Kreyol Music", CanonicalPath = SiteUrls.MyPlaylists(Lang), NoIndex = true };
        return Page();
    }
}
