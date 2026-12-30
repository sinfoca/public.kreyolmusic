using KreyolMusic.Core.Playlists;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;

namespace KreyolMusic.Web.Pages.Playlists;

/// <summary>/{lang}/playlists: the fans' playlists that a moderator approved for everyone.</summary>
public sealed class IndexModel(IPlaylistStore playlists) : SitePageModel
{
    public const int Limit = 120;

    public IReadOnlyList<Playlist> Items { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken ct)
    {
        Items = await playlists.ListedAsync(Limit, ct);
        var meta = new PageMeta
        {
            Title = T("playlists.title") + " | Kreyol Music",
            Description = T("playlists.lead"),
            CanonicalPath = SiteUrls.Playlists(Lang),
        };
        AddLanguageAlternates(meta, SiteUrls.Playlists);
        Meta = meta;
    }
}
