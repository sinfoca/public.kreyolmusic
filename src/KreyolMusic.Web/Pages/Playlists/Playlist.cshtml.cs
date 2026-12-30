using System.Globalization;
using KreyolMusic.Core.Playlists;
using KreyolMusic.Core.Routing;
using KreyolMusic.Core.Social;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Playlists;

/// <summary>/{lang}/playlists/{id}/{slug}[?track=n]: a fan's playlist. With a number it opens on that song and
/// plays on to the end of the list. Works by link at once; search engines may list it only when approved.</summary>
public sealed class PlaylistModel(IPlaylistStore playlists, StorageOptions storage, SocialBlockLoader socialLoader) : SitePageModel
{
    [BindProperty(SupportsGet = true)] public long Id { get; set; }

    public Playlist Playlist { get; private set; } = null!;
    public IReadOnlyList<PlaylistTrack> Tracks { get; private set; } = [];

    /// <summary>The number of the song being played (1-based).</summary>
    public int? Playing { get; private set; }
    public int? FirstPlayable { get; private set; }
    public string? EmbedUrl { get; private set; }
    public string ShareUrl { get; private set; } = "";

    /// <summary>Comments and reactions; null while the list is private or taken down.</summary>
    public SocialBlock? Social { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var playlist = await playlists.GetAsync(Id, User.MemberId(), ct);
        if (playlist is null) return NotFound();
        Tracks = await playlists.TracksAsync(Id, ct);
        var canonical = SiteUrls.Playlist(Lang, playlist.PlaylistId, playlist.Slug);

        // Not permanent: the owner can rename the list and change its songs.
        int? track = null;
        if (Request.Query.TryGetValue("track", out var raw))
        {
            if (!int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n < 1 || n > Tracks.Count)
                return Redirect(canonical);
            track = n;
        }
        if (!string.Equals(Request.Path.Value, canonical, StringComparison.Ordinal))
            return Redirect(SiteUrls.Playlist(Lang, playlist.PlaylistId, playlist.Slug, track));

        Playlist = playlist;
        Playing = track;
        var first = Tracks.ToList().FindIndex(t => t.YouTubeId is not null);
        FirstPlayable = first < 0 ? null : first + 1;
        // Only the chosen song: playlist-player.js goes on to the next ones.
        if (track is { } at && Tracks[at - 1].YouTubeId is { } video)
        {
            EmbedUrl = $"https://www.youtube-nocookie.com/embed/{video}?autoplay=1&rel=0&enablejsapi=1&origin={Uri.EscapeDataString(HttpContext.Origin())}";
            HttpContext.Items[SecurityHeadersMiddleware.YouTubePlayerPage] = true;
        }
        ShareUrl = HttpContext.Origin() + canonical;

        var songs = string.Join(", ", Tracks.Take(5).Select(t => t.Title));
        var meta = new PageMeta
        {
            Title = $"{playlist.Title} | Kreyol Music",
            Description = playlist.Description is { } about ? TextSummary.Describe(about, null)
                : T("playlists.by", playlist.OwnerName) + (songs.Length == 0 ? "" : ": " + songs),
            CanonicalPath = canonical,
            ShareUrl = ShareUrl,
            OgType = "music.playlist",
            ImageUrl = playlist.Covers.Select(c => MediaUrls.Resolve(storage, c)).FirstOrDefault(c => c is not null),
            ImageAlt = playlist.Title,
            NoIndex = playlist.Review != PlaylistRules.Listed || !playlist.IsShared,
        };
        AddLanguageAlternates(meta, l => SiteUrls.Playlist(l, playlist.PlaylistId, playlist.Slug));
        Meta = meta;
        if (playlist.IsShared)
            Social = await socialLoader.LoadAsync(Lang, TargetType.Playlist, playlist.PlaylistId, canonical, "social.comments",
                TempData[SocialBlock.FlashKey] as string, ct);
        return Page();
    }
}
