using KreyolMusic.Core.Content;
using KreyolMusic.Core.Market;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Market;

/// <summary>/{lang}/account/stores/edit[/{id}]: opens a new store or edits one the member owns.</summary>
[Authorize]
[RequestFormLimits(MultipartBodyLengthLimit = 1024 * 1024)]
[RequestSizeLimit(1024 * 1024)]
public sealed class EditModel(IStoreRepository stores, MarketService market, SiteRegistry sites, CurrentFan current,
    TimeProvider time) : SitePageModel
{
    [BindProperty] public string? Name { get; set; }
    [BindProperty] public string? Tagline { get; set; }
    [BindProperty] public string? Description { get; set; }
    [BindProperty] public string? ShopUrl { get; set; }
    [BindProperty] public int SiteId { get; set; }
    [BindProperty] public IFormFile? Logo { get; set; }
    [BindProperty] public bool RemoveLogo { get; set; }

    public Store? Existing { get; private set; }
    public IReadOnlyList<Site> Sites { get; private set; } = [];
    public string? Error { get; private set; }

    public async Task<IActionResult> OnGetAsync(long? id, CancellationToken ct)
    {
        if (await GuardAsync(id, ct) is { } stop) return stop;
        if (Existing is { } s) (Name, Tagline, Description, ShopUrl, SiteId) = (s.Name, s.Tagline, s.Description, s.ShopUrl, s.SiteId);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(long? id, CancellationToken ct)
    {
        if (await GuardAsync(id, ct) is { } stop) return stop;
        byte[]? logo = null;
        if (Logo is { Length: > 0 })
        {
            if (Logo.Length > StoreRules.MaxLogoBytes) { Error = T("market.badLogo"); return Page(); }
            using var ms = new MemoryStream();
            await Logo.CopyToAsync(ms, ct);
            logo = ms.ToArray();
        }
        var siteId = SiteId > 0 && Sites.Any(s => s.SiteId == SiteId) ? SiteId : 0;
        var result = await market.SaveAsync(User.MemberId()!.Value, id, siteId, Name, Tagline, Description, ShopUrl, logo, RemoveLogo, ct);
        switch (result.Outcome)
        {
            case MarketOutcome.Ok:
                TempData["market.flash"] = T(id is null ? "market.created" : "market.saved");
                return Redirect(SiteUrls.MyStores(Lang));
            case MarketOutcome.NotFound: return NotFound();
            case MarketOutcome.NotAllowed: return Redirect(SiteUrls.Join(Lang));
        }
        Error = result.Outcome == MarketOutcome.TooMany ? T("market.tooMany", StoreRules.MaxStoresPerMember)
            : result.Field switch { "url" => T("market.badUrl"), "logo" => T("market.badLogo"), _ => T("market.badName") };
        return Page();
    }

    private async Task<IActionResult?> GuardAsync(long? id, CancellationToken ct)
    {
        var me = await current.GetAsync(ct);
        if (me is null) return Redirect(SiteUrls.SignIn(Lang));
        if (me.Status == Core.Fans.MemberStatus.Pending) return Redirect(SiteUrls.Join(Lang));
        if (id is { } storeId)
        {
            Existing = await stores.GetAsync(storeId, time.GetUtcNow(), ct);
            if (Existing is null || Existing.MemberId != me.MemberId) return NotFound();
        }
        Sites = await sites.AllAsync(ct);
        Meta = new PageMeta
        {
            Title = T(Existing is null ? "market.open" : "market.edit") + " | Kreyol Music",
            CanonicalPath = SiteUrls.StoreEdit(Lang, id), NoIndex = true,
        };
        return null;
    }
}
