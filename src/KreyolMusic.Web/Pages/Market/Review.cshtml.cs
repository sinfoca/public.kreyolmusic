using KreyolMusic.Core.Content;
using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Market;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace KreyolMusic.Web.Pages.Market;

/// <summary>/{lang}/marketplace/{id}/review/new: a member grades a business they bought from, or corrects their review.
/// The team reads it before it appears.</summary>
[Authorize]
[EnableRateLimiting("fan-write")]
[RequestSizeLimit(TrustUploads.MaxRequest)]
public sealed class ReviewModel(IStoreRepository stores, ITrustStore trust, IFanStore fans, CurrentFan current, TimeProvider time) : SitePageModel
{
    [BindProperty] public int Stars { get; set; }
    [BindProperty] public string? Bought { get; set; }
    /// <summary>"2026-11".</summary>
    [BindProperty] public string? Month { get; set; }
    [BindProperty] public string? Body { get; set; }
    [BindProperty] public IFormFile? Receipt { get; set; }
    [BindProperty] public bool Honest { get; set; }

    public Store Store { get; private set; } = null!;
    public MyReview? Mine { get; private set; }
    public bool Sent { get; private set; }
    public bool IsOwner { get; private set; }
    public string? Error { get; private set; }
    public string StoreUrl => SiteUrls.Store(Lang, Store.StoreId, Slug.From(Store.Name, "store"));

    /// <summary>The last two years' months, newest first (and the month already on the review).</summary>
    public IEnumerable<DateOnly> Months
    {
        get
        {
            var now = DateOnly.FromDateTime(ContestText.Local(time.GetUtcNow()));
            var list = Enumerable.Range(0, 24).Select(i => new DateOnly(now.Year, now.Month, 1).AddMonths(-i));
            return Mine is { } m && !list.Contains(m.BoughtOn) ? list.Append(m.BoughtOn) : list;
        }
    }

    public async Task<IActionResult> OnGetAsync(long id, bool sent, CancellationToken ct)
    {
        if (await LoadAsync(id, ct) is { } stop) return stop;
        Sent = sent && Mine is not null;
        if (Mine is { } m) (Stars, Bought, Month, Body) = (m.Stars, m.Bought, m.BoughtOn.ToString("yyyy-MM"), m.Body);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(long id, CancellationToken ct)
    {
        if (await LoadAsync(id, ct) is { } stop) return stop;
        if (IsOwner) return Page();
        var today = DateOnly.FromDateTime(ContestText.Local(time.GetUtcNow()));
        var bought = TrustRules.Text(Bought, TrustRules.MaxBought);
        var body = TrustRules.Text(Body, TrustRules.MaxReview);
        var month = TrustRules.Month(Month, today);
        var (fileOk, receipt) = await TrustUploads.ReadAsync(Receipt, allowPdf: false, ct);
        Error = Stars is < 1 or > 5 ? T("trust.badStars") : bought is null || month is null || body is null ? T("trust.badReview")
            : !fileOk ? T("trust.badFile") : !Honest ? T("trust.badHonest") : null;
        if (Error is not null) return Page();
        var me = User.MemberId()!.Value;
        var now = time.GetUtcNow();
        var result = await trust.SaveReviewAsync(id, me, new ReviewInput(Stars, bought!, month!.Value, body!, receipt), now, ct);
        if (result is not (ReviewStatus.Waiting or ReviewStatus.Shown)) return NotFound();
        await fans.AuditAsync(new AuditEntry("review.save", me, null, HttpContext.ClientIp(), HttpContext.UserAgent(), $"store:{id}"), now, ct);
        return Redirect(SiteUrls.StoreReviewNew(Lang, id) + "?sent=true");
    }

    public async Task<IActionResult> OnPostDeleteAsync(long id, CancellationToken ct)
    {
        if (await LoadAsync(id, ct) is { } stop) return stop;
        await trust.DeleteReviewAsync(id, User.MemberId()!.Value, ct);
        return Redirect(StoreUrl);
    }

    private async Task<IActionResult?> LoadAsync(long id, CancellationToken ct)
    {
        var me = await current.GetAsync(ct);
        if (me is null) return Redirect(SiteUrls.SignIn(Lang));
        if (me.Status == MemberStatus.Pending) return Redirect(SiteUrls.Join(Lang));
        if (me.Status != MemberStatus.Active) return NotFound();
        if (await stores.GetAsync(id, time.GetUtcNow(), ct) is not { IsListed: true } store) return NotFound();
        Store = store;
        IsOwner = store.MemberId == me.MemberId;
        Mine = await trust.MyReviewAsync(id, me.MemberId, ct);
        Meta = new PageMeta { Title = $"{T("trust.write")} | {store.Name} | Kreyol Music", CanonicalPath = SiteUrls.StoreReviewNew(Lang, id), NoIndex = true };
        return null;
    }
}
