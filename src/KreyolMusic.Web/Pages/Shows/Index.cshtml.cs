using KreyolMusic.Core.Content;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Shows;

/// <summary>Shows and broadcasts: /{lang}/shows, or one culture's: /{siteId}/{lang}/shows.
/// The live site's /show and /podcasters redirect here.</summary>
public sealed class IndexModel(IShowRepository shows, SiteRegistry sites) : SitePageModel
{
    [BindProperty(SupportsGet = true)] public int SiteId { get; set; }

    public Site? Site { get; private set; }
    public IReadOnlyList<Site> Sites { get; private set; } = [];
    public IReadOnlyList<ShowSummary> Items { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        // Without a language the choice comes from the cookie or browser, so it can't be permanent.
        if (!Languages.IsSupported(RouteLang)) return Redirect(SiteUrls.Shows(Lang));

        if (SiteId != SiteUrls.GlobalSiteId)
        {
            Site = await sites.FindAsync(SiteId, ct);
            if (Site is null) return NotFound();
        }
        Sites = await sites.AllAsync(ct);
        Items = await shows.GetShowsAsync(SiteId, ct);

        var title = Site is null ? T("shows.title") : T("shows.cultureTitle", Site.Name.Trim());
        var meta = new PageMeta
        {
            Title = title + " | Kreyol Music",
            Description = T("shows.lead"),
            CanonicalPath = SiteUrls.Shows(Lang, SiteId),
        };
        AddLanguageAlternates(meta, l => SiteUrls.Shows(l, SiteId));
        Meta = meta;
        return Page();
    }
}
