using KreyolMusic.Core.Content;
using KreyolMusic.Core.Market;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Market;

/// <summary>/{lang}/marketplace/{id}/{slug}, or /{siteId}/{lang}/businesses/{id}/{slug} from a culture's directory: one business, with the contact buttons its category uses. The public sees it only while it is listed;
/// its owner and admins always can (with a note saying why it isn't public).</summary>
public sealed class StoreModel(IStoreRepository stores, BusinessCatalog catalog, SiteRegistry sites, CurrentFan current,
    TimeProvider time) : SitePageModel
{
    public BusinessCategory? Category { get; private set; }
    public BusinessSubcategory? Subcategory { get; private set; }

    /// <summary>The contact buttons to show, in the category's order: the details it uses that are filled in.</summary>
    public IReadOnlyList<string> Actions { get; private set; } = [];
    public IReadOnlyList<StorePhoto> Photos { get; private set; } = [];
    public Store Store { get; private set; } = null!;
    /// <summary>The company that lists it, when the owner has a business account.</summary>
    public string? Company { get; private set; }
    public Site? Culture { get; private set; }
    public bool IsOwnerView { get; private set; }
    /// <summary>The culture whose directory the visitor came from (its links stay there), or null.</summary>
    public int? BrowseSiteId { get; private set; }
    public IReadOnlyList<string> Paragraphs { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(int? siteId, long id, string? slug, CancellationToken ct)
    {
        var store = await stores.GetAsync(id, time.GetUtcNow(), ct);
        if (store is null) return NotFound();
        // Inside a culture, a business of another culture is shown at its main address.
        if (siteId is > 0 && store.SiteId > 0 && store.SiteId != siteId)
            return RedirectPermanent(SiteUrls.Store(Lang, store.StoreId, Slug.From(store.Name, "store")));
        BrowseSiteId = siteId is > 0 && await sites.FindAsync(siteId.Value, ct) is not null ? siteId : null;
        if (siteId is > 0 && BrowseSiteId is null) return NotFound();
        if (!store.IsListed)
        {
            var me = await current.GetAsync(ct);
            if (me is null || (me.MemberId != store.MemberId && !me.CanModerate)) return NotFound();
            IsOwnerView = true;
        }
        var expected = Slug.From(store.Name, "store");
        if (slug != expected) return RedirectPermanent(SiteUrls.Store(Lang, store.StoreId, expected, BrowseSiteId));

        Store = store;
        Culture = store.SiteId > 0 ? await sites.FindAsync(store.SiteId, ct) : null;
        Category = (await catalog.AllAsync(ct)).FirstOrDefault(c => c.CategoryId == store.CategoryId);
        Subcategory = Category?.Subcategories.FirstOrDefault(x => x.SubcategoryId == store.SubcategoryId);
        Actions = (Category?.Fields ?? [BusinessField.Website]).Where(f => !string.IsNullOrEmpty(store.Field(f))).ToArray();
        Photos = await stores.PhotosAsync(store.StoreId, ct);
        Company = await stores.CompanyAsync(store.StoreId, ct);
        Paragraphs = (store.Description ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var meta = new PageMeta
        {
            Title = $"{store.Name} | {Subcategory?.Name(Lang) ?? Category?.Name(Lang) ?? T("market.title")} | Kreyol Music",
            Description = store.Tagline ?? T("market.lead"),
            CanonicalPath = SiteUrls.Store(Lang, store.StoreId, expected),
            NoIndex = IsOwnerView,
        };
        AddLanguageAlternates(meta, l => SiteUrls.Store(l, store.StoreId, expected));
        Meta = meta;
        return Page();
    }
}
