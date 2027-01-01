using KreyolMusic.Core.Content;
using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Market;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace KreyolMusic.Web.Pages.Market;

/// <summary>/{lang}/account/stores/{id}/verify: an owner asks for the badge, or answers the team's question about it.</summary>
[Authorize]
[EnableRateLimiting("fan-write")]
[RequestSizeLimit(TrustUploads.MaxRequest)]
public sealed class VerifyModel(IStoreRepository stores, ITrustStore trust, IFanStore fans, CurrentFan current, TrustEmails emails,
    TimeProvider time) : SitePageModel
{
    /// <summary>How long the team has to answer; the page promises it.</summary>
    public const int AnswerDays = 5;

    [BindProperty] public string? Phone { get; set; }
    [BindProperty] public string? BestTime { get; set; }
    [BindProperty] public string? PlaceKind { get; set; }
    [BindProperty] public string? BusinessKind { get; set; }
    [BindProperty] public IFormFile? Place { get; set; }
    [BindProperty] public IFormFile? Business { get; set; }

    public Store Store { get; private set; } = null!;
    public OwnerTrust Trust { get; private set; } = null!;
    public bool CanAsk { get; private set; }
    public string? Error { get; private set; }
    public bool HasFile(string kind) => Trust.IsAsked && Trust.RequestFiles.Contains(kind);

    public async Task<IActionResult> OnGetAsync(long id, CancellationToken ct)
    {
        if (await LoadAsync(id, ct) is { } stop) return stop;
        var shop = BusinessWay.HasPlace(Store.Ways, Store.VisitMode) && Store.Address is not null;
        (Phone, BestTime, PlaceKind, BusinessKind) = Trust.IsAsked
            ? (Trust.RequestPhone, Trust.RequestBestTime, Trust.RequestPlace, Trust.RequestBusiness)
            : (Store.Phone ?? Store.Whatsapp, null, shop ? TrustCheck.Address : TrustCheck.City, TrustCheck.Registration);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(long id, CancellationToken ct)
    {
        if (await LoadAsync(id, ct) is { } stop) return stop;
        if (!CanAsk) return Redirect(SiteUrls.StoreVerify(Lang, id));
        var phone = StoreRules.CleanPhone(Phone);
        var (placeOk, place) = await TrustUploads.ReadAsync(Place, allowPdf: true, ct);
        var (businessOk, business) = await TrustUploads.ReadAsync(Business, allowPdf: true, ct);
        Error = phone is null ? T("market.badPhone")
            : PlaceKind is not (TrustCheck.Address or TrustCheck.City) || BusinessKind is null || !TrustCheck.Business.Contains(BusinessKind) ? T("trust.badMissing")
            : !placeOk || !businessOk ? T("trust.badPaper") : null;
        if (Error is not null) return Page();
        var best = TrustRules.Text(BestTime, TrustRules.MaxBestTime, 1);
        var me = User.MemberId()!.Value;
        var now = time.GetUtcNow();
        var result = await trust.AskBadgeAsync(id, me, new BadgeInput(phone!, best, PlaceKind!, BusinessKind!, place, business), now, ct);
        if (result == "missing")
        {
            Error = T("trust.badMissing");
            return Page();
        }
        if (result == "ok")
        {
            await fans.AuditAsync(new AuditEntry("store.badge_ask", me, null, HttpContext.ClientIp(), HttpContext.UserAgent(), $"store:{id}"), now, ct);
            await emails.TellTeamAsync("Badge request", Store.Name, "/admin/business/badges", ct);
        }
        return Redirect(SiteUrls.StoreVerify(Lang, id));
    }

    private async Task<IActionResult?> LoadAsync(long id, CancellationToken ct)
    {
        var me = await current.GetAsync(ct);
        if (me is null) return Redirect(SiteUrls.SignIn(Lang));
        if (me.Status == MemberStatus.Pending) return Redirect(SiteUrls.Join(Lang));
        var now = time.GetUtcNow();
        if (await stores.GetAsync(id, now, ct) is not { } store || store.MemberId != me.MemberId || store.Status == StoreStatus.Suspended
            || (await trust.MineAsync(me.MemberId, now, ct)).GetValueOrDefault(id) is not { } mine) return NotFound();
        (Store, Trust, CanAsk) = (store, mine, mine.CanAsk(now));
        Meta = new PageMeta { Title = $"{T("trust.getVerified")} | {store.Name} | Kreyol Music", CanonicalPath = SiteUrls.StoreVerify(Lang, id), NoIndex = true };
        return null;
    }
}
