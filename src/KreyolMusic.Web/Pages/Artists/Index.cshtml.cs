using System.Globalization;
using KreyolMusic.Core.Content;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Artists;

/// <summary>Artist directory. Every culture: /{lang}/artists. One culture: /{siteId}/{lang}/artists.
/// Either can narrow to /type/{roleId}. Paging and search stay in the query string (?page=2&amp;q=).</summary>
public sealed class IndexModel(IArtistRepository artists, SongCatalog catalog, SiteRegistry sites, TimeProvider time) : SitePageModel
{
    [BindProperty(SupportsGet = true)] public int SiteId { get; set; }
    [BindProperty(SupportsGet = true)] public int? RoleId { get; set; }

    public Site? Site { get; private set; }
    public IReadOnlyList<Site> Sites { get; private set; } = [];
    public IReadOnlyList<ArtistRole> Roles { get; private set; } = [];
    public ArtistRole? Role { get; private set; }
    public ArtistPage Results { get; private set; } = null!;
    /// <summary>For visitors who don't know a name yet: a few artists, each with a song to press and hear.</summary>
    public IReadOnlyList<(TrackHit Song, ArtistSummary? Artist)> Ideas { get; private set; } = [];
    public int Mix { get; private set; }
    /// <summary>Artists with a name close to a search that found none.</summary>
    public IReadOnlyList<SongCatalog.SongArtist> Closest { get; private set; } = [];
    public string? Search { get; private set; }
    public string Heading { get; private set; } = "";

    public string ListUrl(int? roleId = null) => SiteUrls.Artists(Lang, SiteId, roleId);

    public string PageUrl(int page)
    {
        var query = new List<string>();
        if (page > 1) query.Add("page=" + page.ToString(CultureInfo.InvariantCulture));
        if (Search is not null) query.Add("q=" + Uri.EscapeDataString(Search));
        var path = ListUrl(Role?.RoleId);
        return query.Count == 0 ? path : path + "?" + string.Join("&", query);
    }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        // Old links (/artists?type=band&site=6, or any language with ?type=&culture=) move into the path.
        var langless = !Languages.IsSupported(RouteLang);
        var query = Request.Query;
        if (langless || query.ContainsKey("type") || query.ContainsKey("site") || query.ContainsKey("culture"))
        {
            var site = Read(query["culture"]) ?? Read(query["site"]) ?? SiteId;
            int? role = RoleId;
            var type = query["type"].ToString().Trim().ToLowerInvariant();
            if (type.Length > 0)
            {
                var all = await artists.GetRolesAsync(SiteUrls.GlobalSiteId, Lang, ct);
                role = Read(type) ?? all.FirstOrDefault(r => r.Key == type)?.RoleId ?? role;
            }
            var rest = query.Where(kv => kv.Key is "page" or "q")
                .Select(kv => kv.Key + "=" + Uri.EscapeDataString(kv.Value.ToString())).ToList();
            var target = SiteUrls.Artists(Lang, site, role) + (rest.Count == 0 ? "" : "?" + string.Join("&", rest));
            // Without a language the choice comes from the cookie or browser, so it can't be permanent.
            return langless ? Redirect(target) : RedirectPermanent(target);
        }

        if (SiteId != SiteUrls.GlobalSiteId)
        {
            Site = await sites.FindAsync(SiteId, ct);
            if (Site is null) return NotFound();
        }
        Sites = await sites.AllAsync(ct);
        Roles = await artists.GetRolesAsync(SiteId, Lang, ct);
        if (RoleId is { } roleId)
        {
            Role = Roles.FirstOrDefault(r => r.RoleId == roleId);
            if (Role is null) return NotFound();
        }

        var page = 1;
        Search = CleanSearch();
        if (query.TryGetValue("page", out var rawPage) &&
            (!int.TryParse(rawPage, NumberStyles.None, CultureInfo.InvariantCulture, out page) || page < 2))
            return RedirectPermanent(PageUrl(1));

        Results = await artists.GetArtistsPageAsync(new ArtistListQuery(SiteId, Lang, Role?.RoleId, page, Search: Search), ct);
        if (page > 1 && Results.Items.Count == 0) return NotFound();
        if (page == 1 && Search is null && Site is null && Role is null)
        {
            Mix = Music.IndexModel.MixOf(query["mix"]);
            var seed = Music.IndexModel.MixSeed(DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime), Mix);
            Ideas = (await catalog.GetAsync(ct)).MixArtists(seed, 4).Select(i => (i.Song, (ArtistSummary?)i.Artist)).ToList();
        }
        if (Results.Total == 0 && Search is not null)
            Closest = (await catalog.GetAsync(ct)).Search(Search, 0, 0, 6, 0).Artists;

        var parts = new List<string>();
        if (Site is not null) parts.Add(Site.Name.Trim());
        parts.Add(Role?.Title ?? T("artists.title"));
        Heading = string.Join(" · ", parts);

        var title = Heading + (page > 1 ? " · " + T("news.page", page, Results.PageCount) : "");
        var suffix = page > 1 ? "?page=" + page : "";
        var meta = new PageMeta
        {
            Title = title + " | Kreyol Music",
            Description = T("artists.lead"),
            CanonicalPath = ListUrl(Role?.RoleId) + suffix,
            NoIndex = Search is not null,
        };
        AddLanguageAlternates(meta, l => SiteUrls.Artists(l, SiteId, Role?.RoleId) + suffix);
        Meta = meta;
        return Page();
    }

    private static int? Read(string? v) =>
        int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : null;

    private string? CleanSearch()
    {
        var q = Request.Query["q"].ToString().Trim();
        if (q.Length == 0) return null;
        return q.Length > NewsListQuery.MaxSearchLength ? q[..NewsListQuery.MaxSearchLength] : q;
    }
}
