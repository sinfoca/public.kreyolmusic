using KreyolMusic.Core.Content;
using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Market;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace KreyolMusic.Web.Pages.Market;

/// <summary>/{lang}/account/stores/{id}/reviews: an owner reads and answers the reviews of one business, asks the team to
/// check one that breaks the rules, and gets the link to send to customers.</summary>
[Authorize]
[EnableRateLimiting("fan-write")]
public sealed class MyReviewsModel(IStoreRepository stores, ITrustStore trust, CurrentFan current, EmailLinks links, TimeProvider time) : SitePageModel
{
    public const int MaxShown = 200;
    public Store Store { get; private set; } = null!;
    public OwnerTrust Trust { get; private set; } = null!;
    public IReadOnlyList<StoreReview> Reviews { get; private set; } = [];
    public string? Flash { get; private set; }
    /// <summary>The full address of "Write a review", to send to customers.</summary>
    public string AskLink => SiteUrls.Absolute(links.BaseUrl, SiteUrls.StoreReviewNew(Lang, Store.StoreId));

    public async Task<IActionResult> OnGetAsync(long id, CancellationToken ct)
    {
        if (await LoadAsync(id, ct) is { } stop) return stop;
        Flash = TempData["market.flash"] as string;
        return Page();
    }

    public async Task<IActionResult> OnPostReplyAsync(long id, long reviewId, string? reply, CancellationToken ct)
    {
        if (await LoadAsync(id, ct) is { } stop) return stop;
        var text = TrustRules.Text(reply, TrustRules.MaxReply);
        if (text is null && !string.IsNullOrWhiteSpace(reply)) return Back(id, T("trust.badReply", TrustRules.MaxReply));
        if (!await trust.ReplyAsync(reviewId, User.MemberId()!.Value, text, time.GetUtcNow(), ct)) return NotFound();
        return Back(id, T(text is null ? "trust.replyGone" : "trust.replySent"));
    }

    public async Task<IActionResult> OnPostDisputeAsync(long id, long reviewId, string? reason, string? why, CancellationToken ct)
    {
        if (await LoadAsync(id, ct) is { } stop) return stop;
        if (!ReviewRule.IsValid(reason)) return Back(id, T("trust.badReason"));
        if (!await trust.DisputeAsync(reviewId, User.MemberId()!.Value, reason!, TrustRules.Text(why, TrustRules.MaxMessage, 1), time.GetUtcNow(), ct)) return NotFound();
        return Back(id, T("trust.disputeSent"));
    }

    private IActionResult Back(long id, string message)
    {
        TempData["market.flash"] = message;
        return Redirect(SiteUrls.StoreReviews(Lang, id));
    }

    private async Task<IActionResult?> LoadAsync(long id, CancellationToken ct)
    {
        var me = await current.GetAsync(ct);
        if (me is null) return Redirect(SiteUrls.SignIn(Lang));
        if (me.Status == MemberStatus.Pending) return Redirect(SiteUrls.Join(Lang));
        var now = time.GetUtcNow();
        if (await stores.GetAsync(id, now, ct) is not { } store || store.MemberId != me.MemberId || store.Status == StoreStatus.Suspended
            || (await trust.MineAsync(me.MemberId, now, ct)).GetValueOrDefault(id) is not { } mine) return NotFound();
        (Store, Trust) = (store, mine);
        Reviews = await trust.OwnerReviewsAsync(id, me.MemberId, MaxShown, ct);
        Meta = new PageMeta { Title = $"{T("trust.yourReviews")} | {store.Name} | Kreyol Music", CanonicalPath = SiteUrls.StoreReviews(Lang, id), NoIndex = true };
        return null;
    }
}
