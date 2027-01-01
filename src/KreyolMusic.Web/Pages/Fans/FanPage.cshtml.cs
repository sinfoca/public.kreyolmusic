using KreyolMusic.Core.Content;
using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Follow;
using KreyolMusic.Core.Playlists;
using KreyolMusic.Core.Routing;
using KreyolMusic.Core.Social;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Fans;

/// <summary>/{lang}/fans/{id}/{slug}: a fan's page for other fans, with only what the fan chose to show (Fans/PageSettings).
/// Search engines are asked to leave it out. Their email, city and events are never on it.</summary>
public sealed class FanPageModel(IFanConnectionStore store, IFollowRepository follows, IPlaylistStore playlists, SiteRegistry sites) : SitePageModel
{
    private const int PostLimit = 20;

    [BindProperty(SupportsGet = true)] public Guid Id { get; set; }

    public FanPage Fan { get; private set; } = null!;
    public bool IsMine { get; private set; }
    public Site? Site { get; private set; }
    public IReadOnlyList<string> Genres { get; private set; } = [];
    public IReadOnlyList<FollowedArtist> Artists { get; private set; } = [];
    public IReadOnlyList<Playlist> Playlists { get; private set; } = [];
    public IReadOnlyList<FanPost> Posts { get; private set; } = [];
    public string Path { get; private set; } = "";

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var me = User.MemberId();
        if (await store.GetPageAsync(Id, me, ct) is not { } fan) return NotFound();
        Path = SiteUrls.Fan(Lang, fan.MemberId, fan.Name);
        // Not permanent: the name in the address changes with the fan's.
        if (Request.Path.Value != Path) return Redirect(Path + Request.QueryString);
        Fan = fan;
        IsMine = fan.MemberId == me;
        var show = fan.Settings;
        if (show.ShowCulture && fan.SiteId is { } site) Site = await sites.FindAsync(site, ct);
        if (show.ShowGenres) Genres = fan.Genres.Select(KreyolMusic.Core.Fans.Genres.Name).OfType<string>().ToList();
        if (show.ShowArtists) Artists = await follows.MineAsync(fan.MemberId, ct);
        if (show.ShowPlaylists) Playlists = (await playlists.MineAsync(fan.MemberId, ct: ct)).Where(p => p.IsShared && p.TrackCount > 0).ToList();
        Posts = await store.PostsAsync(fan.MemberId, PostLimit, ct);
        Meta = new PageMeta { Title = fan.Name + " | Kreyol Music", CanonicalPath = Path, NoIndex = true };
        return Page();
    }
}
