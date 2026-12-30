using Ganss.Xss;
using KreyolMusic.Core.Content;
using KreyolMusic.Core.Follow;
using KreyolMusic.Core.Routing;
using KreyolMusic.Core.Translation;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Artists;

/// <summary>/{lang}/artists/{id}/{slug}. A wrong or missing slug, or the legacy /artists/{id},
/// gets a 301 to the canonical address.</summary>
public sealed class ProfileModel(IArtistRepository artists, SiteRegistry sites, HtmlSanitizer sanitizer,
    StorageOptions storage, ReleaseCatalog catalog, IFollowRepository follows, IContentRepository content,
    ITranslationStore translations, KreyolMusic.Core.Alerts.IAlertStore alerts, TimeProvider time) : SitePageModel
{

    /// <summary>Names shorter than this match too many unrelated stories to search the news for.</summary>
    public const int MinNewsNameLength = 4;

    public FollowState Follow { get; private set; } = new(0, false);
    /// <summary>Asks a fan who follows whether to email them what is new.</summary>
    public EmailAsk? EmailAsk { get; private set; }
    public IReadOnlyList<ArticleSummary> News { get; private set; } = [];
    public IReadOnlyList<Site> Sites { get; private set; } = [];
    public string? Flash { get; private set; }


    /// <summary>Albums shown before the rest fold away.</summary>
    public const int AlbumsShown = 6;

    /// <summary>The artist's songs grouped by album (cover, label, year), newest first.</summary>
    public IReadOnlyList<DiscographyAlbum> Albums { get; private set; } = [];

    public IReadOnlyList<Collaborator> Collaborators { get; private set; } = [];

    /// <summary>Absolute address of this profile, for the share buttons.</summary>
    public string ShareUrl { get; private set; } = "";

    /// <summary>The newest album's first song by this artist, for the Play button.</summary>
    public string? PlayUrl => Albums.Count == 0 ? null
        : SiteUrls.Release(Lang, Albums[0].ReleaseId, Albums[0].Slug, Albums[0].Tracks[0].TrackNumber) + "#player";

    public (int First, int Last)? Years
    {
        get
        {
            var years = Albums.Where(a => a.ReleaseDate is not null).Select(a => a.ReleaseDate!.Value.Year).ToList();
            return years.Count == 0 ? null : (years.Min(), years.Max());
        }
    }

    public IReadOnlyList<Label> Labels => Albums.Where(a => a.Label is not null).Select(a => a.Label!)
        .DistinctBy(l => l.LabelId).ToList();

    /// <summary>?by=label groups the albums by label instead of by year.</summary>
    public bool ByLabel { get; private set; }

    public sealed record AlbumGroup(string Title, IReadOnlyList<DiscographyAlbum> Albums);

    /// <summary>Whole groups until <see cref="AlbumsShown"/> albums are on the page; the rest fold away.</summary>
    public IReadOnlyList<AlbumGroup> ShownGroups { get; private set; } = [];
    public IReadOnlyList<AlbumGroup> FoldedGroups { get; private set; } = [];

    public string SortUrl(bool byLabel) =>
        SiteUrls.Artist(Lang, Artist.ArtistId, Artist.Slug) + (byLabel ? "?by=label" : "") + "#discography";

    private void GroupAlbums()
    {
        var other = T("artists.otherLabel");
        var groups = ByLabel
            ? Albums.GroupBy(x => x.Label?.Name.Trim() ?? other)
                .OrderBy(g => g.Key == other).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .Select(g => new AlbumGroup(g.Key, g.ToList())).ToList()
            : Albums.GroupBy(x => x.ReleaseDate?.Year.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? T("artists.undated"))
                .Select(g => new AlbumGroup(g.Key, g.ToList())).ToList();
        var shown = new List<AlbumGroup>();
        var count = 0;
        foreach (var g in groups)
        {
            if (count >= AlbumsShown) break;
            shown.Add(g);
            count += g.Albums.Count;
        }
        ShownGroups = shown;
        FoldedGroups = groups.Skip(shown.Count).ToList();
    }

    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? Slug { get; set; }

    public Artist Artist { get; private set; } = null!;
    public Site? Site { get; private set; }
    public string? SafeBio { get; private set; }

    /// <summary>The biography is shown in another language than the page's.</summary>
    public bool BioIsFallback => SafeBio is not null && Artist.BioLang is not null && Artist.BioLang != Lang;

    /// <summary>The biography shown is an automatic translation.</summary>
    public bool BioIsAutomatic { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var urlLang = Languages.IsSupported(RouteLang) ? RouteLang! : Languages.Default;
        RouteLang = urlLang;

        var artist = await artists.GetArtistAsync(Id, urlLang, ct);
        if (artist is null) return NotFound();

        var canonicalPath = SiteUrls.Artist(urlLang, artist.ArtistId, artist.Slug);
        if (!string.Equals(Request.Path.Value, canonicalPath, StringComparison.Ordinal))
            return RedirectPermanent(canonicalPath + Request.QueryString);

        Artist = artist;
        Site = artist.SiteId > 0 ? await sites.FindAsync(artist.SiteId, ct) : null;
        ByLabel = Request.Query["by"] == "label";
        if (artist.Songs.Count > 0)
        {
            Albums = Discography.Build(artist.Songs, await catalog.GetAsync(ct));
            GroupAlbums();
            var releases = new Dictionary<long, Release>();
            foreach (var al in Albums.Take(Discography.CollaboratorAlbums))
                if (await catalog.GetReleaseAsync(al.ReleaseId, ct) is { } rel) releases[al.ReleaseId] = rel;
            Collaborators = Discography.Collaborators(artist.ArtistId, Albums, releases);
        }
        var bio = artist.BioHtml is null ? null : sanitizer.Sanitize(artist.BioHtml);
        SafeBio = string.IsNullOrWhiteSpace(TextSummary.StripTags(bio)) ? null : bio;
        if (SafeBio is not null && artist.BioLang == urlLang)
            BioIsAutomatic = await translations.IsAutomaticAsync(TranslationKind.Artist, artist.ArtistId, urlLang, ct);

        ShareUrl = HttpContext.Origin() + canonicalPath;
        Flash = TempData[FollowModel.FlashKey] as string;
        Follow = await follows.GetStateAsync(User.MemberId(), artist.ArtistId, ct);
        EmailAsk = await EmailAsk.AfterFollowAsync(alerts, User.MemberId(), Follow.Following, urlLang, canonicalPath + "#follow", time.GetUtcNow(), ct);
        var name = artist.Name.Trim();
        if (name.Length >= MinNewsNameLength)
        {
            News = (await content.GetNewsPageAsync(new NewsListQuery(SiteUrls.GlobalSiteId, urlLang, PageSize: 4, Search: name), ct)).Items;
            if (News.Count > 0) Sites = await sites.AllAsync(ct);
        }
        var description = TextSummary.Describe(null, SafeBio)
                          ?? T("artists.description", artist.Name, Site?.Name.Trim() ?? "Kreyol Music");
        var image = MediaUrls.Resolve(storage, artist.ImagePath);
        var meta = new PageMeta
        {
            Title = $"{artist.Name} | Kreyol Music",
            Description = description,
            CanonicalPath = canonicalPath,
            ShareUrl = ShareUrl,
            OgType = "profile",
            ImageUrl = image,
            ImageAlt = artist.Name,
            JsonLd = JsonLd.Artist(artist, SiteUrls.Absolute(storage.SiteBaseUrl, canonicalPath), image, description),
        };
        AddLanguageAlternates(meta, l => SiteUrls.Artist(l, artist.ArtistId, artist.Slug));
        Meta = meta;
        return Page();
    }
}
