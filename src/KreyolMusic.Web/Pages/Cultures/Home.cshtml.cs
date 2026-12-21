using KreyolMusic.Core.Content;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Cultures;

/// <summary>Culture site home: /{siteId}/{lang}, for site_id 1 and up.</summary>
public sealed class CultureHomeModel(IContentRepository content, SiteRegistry sites) : SitePageModel
{
    [BindProperty(SupportsGet = true)]
    public int SiteId { get; set; }

    public Site Site { get; private set; } = null!;
    public IReadOnlyList<ArticleSummary> Latest { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var site = await sites.FindAsync(SiteId, ct);
        if (site is null) return NotFound();
        Site = site;
        Latest = await content.GetLatestArticlesAsync(SiteId, Lang, 12, ct);

        var meta = new PageMeta
        {
            Title = T("culture.title", site.Name) + " | Kreyol Music",
            CanonicalPath = SiteUrls.CultureHome(SiteId, Lang),
        };
        AddLanguageAlternates(meta, l => SiteUrls.CultureHome(SiteId, l));
        Meta = meta;
        return Page();
    }
}
