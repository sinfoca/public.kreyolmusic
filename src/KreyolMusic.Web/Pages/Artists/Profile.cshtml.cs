using Ganss.Xss;
using KreyolMusic.Core.Content;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Artists;

/// <summary>/{lang}/artists/{id}/{slug}. A wrong or missing slug, or the legacy /artists/{id},
/// gets a 301 to the canonical address.</summary>
public sealed class ProfileModel(IArtistRepository artists, SiteRegistry sites, HtmlSanitizer sanitizer,
    StorageOptions storage) : SitePageModel
{
    /// <summary>Songs shown before the rest fold away.</summary>
    public const int SongsShown = 10;

    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? Slug { get; set; }

    public Artist Artist { get; private set; } = null!;
    public Site? Site { get; private set; }
    public string? SafeBio { get; private set; }

    /// <summary>The biography is shown in another language than the page's.</summary>
    public bool BioIsFallback => SafeBio is not null && Artist.BioLang is not null && Artist.BioLang != Lang;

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
        var bio = artist.BioHtml is null ? null : sanitizer.Sanitize(artist.BioHtml);
        SafeBio = string.IsNullOrWhiteSpace(TextSummary.StripTags(bio)) ? null : bio;

        var description = TextSummary.Describe(null, SafeBio)
                          ?? T("artists.description", artist.Name, Site?.Name.Trim() ?? "Kreyol Music");
        var image = MediaUrls.Resolve(storage, artist.ImagePath);
        var meta = new PageMeta
        {
            Title = $"{artist.Name} | Kreyol Music",
            Description = description,
            CanonicalPath = canonicalPath,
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
