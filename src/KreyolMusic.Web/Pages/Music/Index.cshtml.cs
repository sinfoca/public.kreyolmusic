using System.Globalization;
using KreyolMusic.Core.Content;
using KreyolMusic.Core.Playlists;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Music;

/// <summary>/{lang}/music: songs to try and artists for newcomers, what's featured now, the labels, and the latest releases.
/// Also answers the old /music?label=&amp;release=&amp;track= links with a redirect.</summary>
public sealed class IndexModel(IMusicRepository music, SongCatalog catalog, IPlaylistStore playlists, TimeProvider time) : SitePageModel
{
    public const int LatestCount = 12;
    public const int IdeaCount = 6;
    public const int ArtistCount = 12;

    public IReadOnlyList<ReleaseSummary> Featured { get; private set; } = [];
    public IReadOnlyList<Label> Labels { get; private set; } = [];
    public IReadOnlyList<ReleaseSummary> Latest { get; private set; } = [];
    public IReadOnlyList<Playlist> Playlists { get; private set; } = [];
    /// <summary>Songs to press and hear, another mix every day; ?mix=1, 2… for more.</summary>
    public IReadOnlyList<(TrackHit Song, ArtistSummary? Artist)> Ideas { get; private set; } = [];
    /// <summary>The ?mix= shown now.</summary>
    public int Mix { get; private set; }
    public IReadOnlyList<SongCatalog.SongArtist> Artists { get; private set; } = [];
    public int ArtistTotal { get; private set; }
    public MusicSearch Search { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var langless = !Languages.IsSupported(RouteLang);
        var q = Request.Query;
        if (Read(q["release"]) is { } releaseId)
        {
            var release = await music.GetReleaseAsync(releaseId, ct);
            if (release is null) return NotFound();
            // Old links carry a track id; the new ones a track number.
            int? number = Read(q["track"]) is { } trackId ? release.Tracks.FirstOrDefault(t => t.TrackId == trackId)?.Number : null;
            return Moved(SiteUrls.Release(Lang, release.ReleaseId, release.Slug, number), langless);
        }
        if (Read(q["label"]) is { } labelId)
        {
            var label = (await music.GetLabelsAsync(ct)).FirstOrDefault(l => l.LabelId == labelId);
            if (label is null) return NotFound();
            return Moved(SiteUrls.Label(Lang, label.LabelId, label.Slug), langless);
        }
        if (langless) return Redirect(SiteUrls.Music(Lang));

        Search = await MusicSearch.RunAsync(music, catalog, this, SiteUrls.Music(Lang), T("music.search"), q["q"], 0, ct);
        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        if (!Search.Active)
        {
            Playlists = await playlists.ListedAsync(6, ct);
            var all = await catalog.GetAsync(ct);
            Mix = MixOf(q["mix"]);
            Ideas = all.Mix(MixSeed(today, Mix), IdeaCount).Select(s => (s, (ArtistSummary?)null)).ToList();
            Artists = all.TopArtists(ArtistCount);
            ArtistTotal = all.DirectoryCount;
        }
        Featured = await music.GetReleasesAsync(featuredOn: today, limit: 8, ct: ct);
        Labels = (await music.GetLabelsAsync(ct)).Where(l => l.ReleaseCount > 0).ToList();
        Latest = await music.GetReleasesAsync(limit: LatestCount, ct: ct);

        var meta = new PageMeta
        {
            Title = T("music.title") + " | Kreyol Music",
            Description = T("music.lead"),
            CanonicalPath = SiteUrls.Music(Lang),
            NoIndex = Search.Active,
        };
        AddLanguageAlternates(meta, SiteUrls.Music);
        Meta = meta;
        return Page();
    }

    internal static int MixOf(string? mix) => Math.Min(Read(mix) ?? 0, 999);

    /// <summary>Another mix every day, and for every press on "Show other songs".</summary>
    internal static int MixSeed(DateOnly day, int mix) => unchecked(day.DayNumber * 1000003 + mix);

    /// <summary>Old links without a language depend on the visitor's language, so they can't be permanent.</summary>
    private IActionResult Moved(string url, bool langless) => langless ? Redirect(url) : RedirectPermanent(url);

    private static int? Read(string? v) =>
        int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : null;
}
