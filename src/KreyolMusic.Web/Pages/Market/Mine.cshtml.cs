using KreyolMusic.Core.Content;
using KreyolMusic.Core.Market;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Market;

/// <summary>/{lang}/account/stores: the signed-in member's stores, with their status, free period and visits.</summary>
[Authorize]
public sealed class MineModel(IStoreRepository stores, SiteRegistry sites, CurrentFan current, TimeProvider time) : SitePageModel
{
    public IReadOnlyList<Store> Items { get; private set; } = [];
    public IReadOnlyList<Site> Sites { get; private set; } = [];
    public DateTimeOffset Now { get; private set; }
    public string? Flash { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var me = await current.GetAsync(ct);
        if (me is null) return Redirect(SiteUrls.SignIn(Lang));
        if (me.Status == Core.Fans.MemberStatus.Pending) return Redirect(SiteUrls.Join(Lang));
        Now = time.GetUtcNow();
        Items = await stores.MineAsync(me.MemberId, Now, ct);
        Sites = await sites.AllAsync(ct);
        Flash = TempData["market.flash"] as string;
        Meta = new PageMeta { Title = T("market.mine") + " | Kreyol Music", CanonicalPath = SiteUrls.MyStores(Lang), NoIndex = true };
        return Page();
    }

    public string CultureName(int siteId) => siteId == 0 ? T("market.allCultures") : Sites.FirstOrDefault(s => s.SiteId == siteId)?.Name ?? "—";
}
