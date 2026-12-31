using KreyolMusic.Core.Market;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.ViewComponents;

/// <summary>The "Partner store" banner: one listed store at random (for a culture, its stores and
/// the all-culture ones). Shows nothing when no store is listed.</summary>
public sealed class PartnerStoreViewComponent(IStoreRepository stores, ITrustStore trust, TimeProvider time) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync(string lang, int? siteId = null)
    {
        var store = await stores.FeaturedAsync(siteId, time.GetUtcNow(), HttpContext.RequestAborted);
        // Not one the team is looking into.
        if (store is not null && (await trust.CardsAsync([store.StoreId], time.GetUtcNow(), HttpContext.RequestAborted)).GetValueOrDefault(store.StoreId) is { HasNotice: true })
            store = null;
        return store is null ? Content("") : View("~/Pages/Shared/_PartnerStore.cshtml", (lang, store));
    }
}
