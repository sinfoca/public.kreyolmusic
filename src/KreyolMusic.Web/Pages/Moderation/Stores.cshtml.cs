using KreyolMusic.Core.Content;
using KreyolMusic.Core.Market;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Moderation;

/// <summary>/{lang}/moderation/stores: approve new stores (which starts their 6 free months), or suspend them.</summary>
[Authorize]
public sealed class StoresModel(IStoreRepository stores, MarketService market, SiteRegistry sites, CurrentFan current,
    TimeProvider time, BusinessCatalog catalog) : SitePageModel
{
    public IReadOnlyList<BusinessCategory> Categories { get; private set; } = [];
    [BindProperty(SupportsGet = true, Name = "status")] public string Status { get; set; } = StoreStatus.Pending;

    public IReadOnlyList<StoreModerationItem> Items { get; private set; } = [];
    public IReadOnlyList<Site> Sites { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var me = await current.GetAsync(ct);
        if (me is null || !me.CanModerate) return Forbid();
        if (!StoreStatus.IsValid(Status)) Status = StoreStatus.Pending;
        Items = await stores.ListForModerationAsync(Status, time.GetUtcNow(), 500, ct);
        Sites = await sites.AllAsync(ct);
        Categories = await catalog.AllAsync(ct);
        Meta = new PageMeta { Title = T("market.moderation") + " | Kreyol Music", CanonicalPath = SiteUrls.StoreModeration(Lang), NoIndex = true };
        return Page();
    }

    public async Task<IActionResult> OnPostSetAsync(long id, string status, string? tab, CancellationToken ct)
    {
        var outcome = await market.SetStatusAsync(User.MemberId()!.Value, id, status, HttpContext.ClientIp(), HttpContext.UserAgent(), ct);
        return outcome switch
        {
            MarketOutcome.NotAllowed => Forbid(),
            MarketOutcome.NotFound => NotFound(),
            MarketOutcome.Invalid => BadRequest(),
            _ => Redirect($"{SiteUrls.StoreModeration(Lang)}?status={(StoreStatus.IsValid(tab) ? tab : StoreStatus.Pending)}"),
        };
    }

    public string CultureName(int siteId) => siteId == 0 ? T("market.allCultures") : Sites.FirstOrDefault(s => s.SiteId == siteId)?.Name ?? "—";
}
