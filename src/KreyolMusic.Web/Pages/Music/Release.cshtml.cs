using System.Globalization;
using KreyolMusic.Core.Content;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Music;

/// <summary>/{lang}/music/releases/{id}/{slug}[?track=n]. With a track number the page opens on that
/// track and plays it. The canonical address never has ?track, so all shares point at one page.</summary>
public sealed class ReleaseModel(IMusicRepository music, StorageOptions storage) : SitePageModel
{
    [BindProperty(SupportsGet = true)] public long Id { get; set; }

    public Release Release { get; private set; } = null!;
    public Track? Playing { get; private set; }

    /// <summary>The first track that can be played here, for the Play button.</summary>
    public Track? FirstPlayable => Release.Tracks.FirstOrDefault(t => t.YouTubeId is not null);

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var release = await music.GetReleaseAsync(Id, ct);
        if (release is null) return NotFound();
        var canonical = SiteUrls.Release(Lang, release.ReleaseId, release.Slug);

        int? track = null;
        if (Request.Query.TryGetValue("track", out var raw))
        {
            if (!int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n < 1 || n > release.Tracks.Count)
                return RedirectPermanent(canonical);
            track = n;
        }
        if (!string.Equals(Request.Path.Value, canonical, StringComparison.Ordinal))
            return RedirectPermanent(SiteUrls.Release(Lang, release.ReleaseId, release.Slug, track));

        Release = release;
        Playing = track is null ? null : release.Tracks[track.Value - 1];

        var cover = MediaUrls.Resolve(storage, release.CoverPath);
        var description = TextSummary.Describe(release.Description, null) ?? T("music.releaseDescription", release.Title, release.Label.Name);
        var absolute = SiteUrls.Absolute(storage.SiteBaseUrl, canonical);
        var meta = new PageMeta
        {
            Title = (Playing is null ? "" : Playing.Title + " · ") + $"{release.Title} | Kreyol Music",
            Description = description,
            CanonicalPath = canonical,
            OgType = "music.album",
            ImageUrl = cover,
            ImageAlt = release.Title,
            JsonLd = JsonLd.Album(release, absolute, cover, description,
                a => SiteUrls.Absolute(storage.SiteBaseUrl, SiteUrls.Artist(Lang, a.ArtistId, a.Slug))),
        };
        AddLanguageAlternates(meta, l => SiteUrls.Release(l, release.ReleaseId, release.Slug));
        Meta = meta;
        return Page();
    }
}
