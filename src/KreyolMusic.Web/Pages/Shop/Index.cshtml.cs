using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;

namespace KreyolMusic.Web.Pages.Shop;

/// <summary>/{lang}/store: the Kreyol Music store, Ecwid's product browser embedded in the page. Ecwid needs its own
/// scripts, styles, images and checkout frames, so this page alone gets a wider content security policy.</summary>
public sealed class IndexModel(ShopOptions shop) : SitePageModel
{
    public long StoreId => shop.EcwidStoreId;

    public void OnGet()
    {
        HttpContext.Items[SecurityHeadersMiddleware.EcwidPage] = true;
        var meta = new PageMeta
        {
            Title = T("store.title") + " | Kreyol Music",
            Description = T("store.lead"),
            CanonicalPath = SiteUrls.Shop(Lang),
        };
        AddLanguageAlternates(meta, SiteUrls.Shop);
        Meta = meta;
    }
}
