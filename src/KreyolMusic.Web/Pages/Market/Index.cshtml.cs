using KreyolMusic.Core.Content;
using KreyolMusic.Core.Market;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Market;

/// <summary>/{lang}/marketplace: every listed partner store, optionally for one culture (?culture=id).
/// A culture's list also shows the stores that are for all cultures.</summary>
public sealed class IndexModel(IStoreRepository stores, SiteRegistry sites, TimeProvider time) : SitePageModel
{
    public IReadOnlyList<StoreCard> Items { get; private set; } = [];
    public IReadOnlyList<Site> Sites { get; private set; } = [];
    public Site? Culture { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        Sites = await sites.AllAsync(ct);
        if (int.TryParse(Request.Query["culture"], out var siteId) && siteId > 0)
        {
            Culture = Sites.FirstOrDefault(s => s.SiteId == siteId);
            if (Culture is null) return Redirect(SiteUrls.Marketplace(Lang));
        }
        Items = await stores.ListAsync(Culture?.SiteId, time.GetUtcNow(), 200, 0, ct);
        var meta = new PageMeta
        {
            Title = (Culture is null ? T("market.title") : T("market.cultureTitle", Culture.Name)) + " | Kreyol Music",
            Description = T("market.lead"),
            CanonicalPath = SiteUrls.Marketplace(Lang, Culture?.SiteId),
        };
        AddLanguageAlternates(meta, l => SiteUrls.Marketplace(l, Culture?.SiteId));
        Meta = meta;
        return Page();
    }

    public string? CultureName(int siteId) => siteId == 0 ? T("market.allCultures") : Sites.FirstOrDefault(s => s.SiteId == siteId)?.Name;
}
