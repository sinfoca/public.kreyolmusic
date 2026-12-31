using KreyolMusic.Core.Content;
using KreyolMusic.Core.Market;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Market;

/// <summary>/{lang}/account/stores: the signed-in member's businesses, with their status, ways to buy and visits.</summary>
[Authorize]
public sealed class MineModel(IStoreRepository stores, SiteRegistry sites, CurrentFan current, TimeProvider time,
    BusinessCatalog catalog, KreyolMusic.Core.Credits.ICreditStore credits, ITrustStore trust) : SitePageModel
{
    public IReadOnlyList<BusinessCategory> Categories { get; private set; } = [];
    public IReadOnlyList<Store> Items { get; private set; } = [];
    public IReadOnlyList<Site> Sites { get; private set; } = [];
    public DateTimeOffset Now { get; private set; }
    public string? Flash { get; private set; }
    /// <summary>What each business costs, by its id; null while credits are switched off.</summary>
    public IReadOnlyDictionary<long, KreyolMusic.Core.Credits.CreditListing>? Costs { get; private set; }
    /// <summary>The badge, requests and reviews of each business, by its id.</summary>
    public IReadOnlyDictionary<long, OwnerTrust> Trust { get; private set; } = new Dictionary<long, OwnerTrust>();
    public int? Balance { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var me = await current.GetAsync(ct);
        if (me is null) return Redirect(SiteUrls.SignIn(Lang));
        if (me.Status == Core.Fans.MemberStatus.Pending) return Redirect(SiteUrls.Join(Lang));
        Now = time.GetUtcNow();
        Items = await stores.MineAsync(me.MemberId, Now, ct);
        Trust = await trust.MineAsync(me.MemberId, Now, ct);
        Balance = await credits.BalanceAsync(me.MemberId, Now, ct);
        if (Balance is not null) Costs = (await credits.ListingsAsync(me.MemberId, Now, ct)).ToDictionary(l => l.StoreId);
        Sites = await sites.AllAsync(ct);
        Categories = await catalog.AllAsync(ct);
        Flash = TempData["market.flash"] as string;
        Meta = new PageMeta { Title = T("market.mine") + " | Kreyol Music", CanonicalPath = SiteUrls.MyStores(Lang), NoIndex = true };
        return Page();
    }

    public string CategoryName(int? categoryId, int? subcategoryId) =>
        BusinessText.CategoryName(Categories, Lang, categoryId, subcategoryId);

    public string CultureName(int siteId) => siteId == 0 ? T("market.allCultures") : Sites.FirstOrDefault(s => s.SiteId == siteId)?.Name ?? "—";
}
