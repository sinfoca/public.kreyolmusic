using System.Net;
using KreyolMusic.Core.Admin;
using KreyolMusic.Core.Market;
using KreyolMusic.Core.Routing;
using Kind = KreyolMusic.Web.Infrastructure.TrustEmails.Kind;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>What admins with the Business section do about badges, reports and reviews: the decision, its line in the admin
/// log, then the message to the people it concerns. Answers with a sentence for the admin.</summary>
public sealed class TrustDesk(ITrustStore trust, IAdminStore admins, TrustEmails emails, TimeProvider time)
{
    public sealed record Answer(bool Ok, string Text);

    private static readonly Answer NotFound = new(false, "It isn't there any more: someone may have dealt with it already.");
    private static readonly Answer Changed = new(false, "It changed since you opened the page. Look at it again, then decide.");

    public async Task<Answer> DecideRequestAsync(AdminUser admin, long requestId, DateTimeOffset seen, string action,
        IReadOnlyList<string> done, string? note, string? message, IPAddress? ip, CancellationToken ct = default)
    {
        if ((await trust.RequestsAsync(admin.UserId, ct)).FirstOrDefault(r => r.RequestId == requestId) is not { } q) return NotFound;
        message = TrustRules.Text(message, TrustRules.MaxMessage);
        if (action is "ask" or "refuse" && message is null) return new(false, "Write a message to the owner first.");
        var ticks = done.Where(d => d is "phone" or "place" or "business").Distinct().ToArray();
        if (action == "give" && ticks.Length < 3) return new(false, "Tick every line before giving the badge.");
        var result = await trust.DecideRequestAsync(admin.UserId, requestId, seen, action, ticks, TrustRules.Text(note, TrustRules.MaxMessage, 1), message, time.GetUtcNow(), ct);
        if (result != "ok") return Problem(result);
        if (action == "save") return new(true, "Saved.");
        await LogAsync(admin, "badge." + action, q.StoreId, ip, ct);
        var (kind, text) = action switch
        {
            "give" => (Kind.Given, $"{q.StoreName} now has the badge."),
            "ask" => (Kind.Ask, $"Your question was sent to {q.StoreName}."),
            _ => (Kind.Refused, "Refused."),
        };
        return Told(text, await emails.SendAsync(kind, q.Owner, q.StoreName,
            l => action == "give" ? StoreUrl(l, q.StoreId, q.StoreName) : SiteUrls.StoreVerify(l, q.StoreId), action == "give" ? null : message, ct));
    }

    public async Task<Answer> SetBadgeAsync(AdminUser admin, long storeId, bool keep, IPAddress? ip, CancellationToken ct = default)
    {
        if ((await trust.BadgesAsync(admin.UserId, time.GetUtcNow(), ct)).FirstOrDefault(b => b.StoreId == storeId) is not { } b) return NotFound;
        var result = await trust.SetBadgeAsync(admin.UserId, storeId, keep, time.GetUtcNow(), ct);
        if (result != "ok") return Problem(result);
        await LogAsync(admin, keep ? "badge.resume" : "badge.remove", storeId, ip, ct);
        return Told(keep ? "The badge shows again." : "The badge is removed.",
            await emails.SendAsync(keep ? Kind.Given : Kind.Gone, b.Owner, b.StoreName, l => keep ? StoreUrl(l, storeId, b.StoreName) : SiteUrls.StoreVerify(l, storeId), ct: ct));
    }

    public async Task<Answer> ActOnCaseAsync(AdminUser admin, long storeId, string action, string? text, long lastReport, bool tellOwner,
        IPAddress? ip, CancellationToken ct = default)
    {
        if ((await trust.CasesAsync(admin.UserId, time.GetUtcNow(), ct)).FirstOrDefault(c => c.StoreId == storeId) is not { } c) return NotFound;
        var clean = TrustRules.Text(text, action == "notice" ? TrustRules.MaxNotice : TrustRules.MaxMessage);
        if (action == "ask" && clean is null) return new(false, "Write a message to the owner first.");
        if (clean is null && !string.IsNullOrWhiteSpace(text)) return new(false, "The text is too short or too long.");
        var result = await trust.ActOnCaseAsync(admin.UserId, storeId, action, action is "ask" or "notice" ? clean : null, lastReport, time.GetUtcNow(), ct);
        if (result != "ok") return Problem(result);
        await LogAsync(admin, "report." + action, storeId, ip, ct);
        var (kind, answer) = action switch
        {
            "ask" => (Kind.CaseAsk, $"Your message was sent to {c.StoreName}."),
            "notice" => (tellOwner ? Kind.Notice : null, "Visitors now see the notice."),
            "unnotice" => (null, "The notice is gone."),
            "suspend" => (Kind.Suspended, "The listing is hidden. You can put it back under Listings, Suspended."),
            _ => ((string?)null, "The reports are closed."),
        };
        if (kind is null) return new(true, answer);
        return Told(answer, await emails.SendAsync(kind, c.Owner, c.StoreName,
            l => kind == Kind.Notice ? StoreUrl(l, storeId, c.StoreName) : SiteUrls.MyStores(l), kind == Kind.CaseAsk ? clean : null, ct));
    }

    public async Task<Answer> DecideReviewAsync(AdminUser admin, long reviewId, DateTimeOffset seen, string action, bool receiptOk,
        string? reason, IPAddress? ip, CancellationToken ct = default)
    {
        if ((await trust.AdminReviewsAsync(admin.UserId, "", reviewId, 1, ct)).FirstOrDefault() is not { } r) return NotFound;
        if (action is "refuse" or "remove" && !ReviewRule.IsValid(reason)) return new(false, "Choose the rule it breaks first.");
        var result = await trust.DecideReviewAsync(admin.UserId, reviewId, seen, action, receiptOk, reason, time.GetUtcNow(), ct);
        if (result != "ok") return Problem(result);
        await LogAsync(admin, "review." + action, r.StoreId, ip, ct);
        string Page(string l) => StoreUrl(l, r.StoreId, r.StoreName) + "#reviews";
        string Mine(string l) => SiteUrls.StoreReviewNew(l, r.StoreId);
        string Owners(string l) => SiteUrls.StoreReviews(l, r.StoreId);
        var why = reason is null ? null : UiText.Get(r.Reviewer.Lang, "trust.rule." + reason);
        var disputed = r.DisputeState is "open" or "asked";
        switch (action)
        {
            case "show":
                return Told("The review is on the page.", await emails.SendAsync(Kind.Shown, r.Reviewer, r.StoreName, Page, ct: ct)
                    & await emails.SendAsync(Kind.NewReview, r.Owner, r.StoreName, Owners, ct: ct));
            case "refuse":
                return Told("Refused.", await emails.SendAsync(Kind.ReviewRefused, r.Reviewer, r.StoreName, Mine, why, ct));
            case "ask":
                return Told("Your question was sent to the reviewer.", await emails.SendAsync(Kind.Proof, r.Reviewer, r.StoreName, Mine, ct: ct));
            case "keep":
                return Told("The review stays.", await emails.SendAsync(Kind.Kept, r.Owner, r.StoreName, Owners, ct: ct));
            case "remove":
                var told = await emails.SendAsync(Kind.ReviewRemoved, r.Reviewer, r.StoreName, Mine, why, ct);
                if (disputed) told &= await emails.SendAsync(Kind.Won, r.Owner, r.StoreName, Owners, ct: ct);
                return Told("The review is removed.", told);
            default:
                return new(true, "The owner's reply is gone.");
        }
    }

    private Task LogAsync(AdminUser admin, string action, long storeId, IPAddress? ip, CancellationToken ct) =>
        admins.LogAsync(admin.UserId, admin.Email, "business." + action, $"store:{storeId}", ip, time.GetUtcNow(), ct);

    private static Answer Told(string text, bool sent) => new(true, sent ? text : text + " The email about it could not be sent.");

    private static Answer Problem(string result) => result switch
    {
        "changed" => Changed, "not_found" => NotFound, "not_allowed" => new(false, "You don't have access to that."), _ => new(false, "That can't be done here."),
    };

    private static string StoreUrl(string lang, long id, string name) => SiteUrls.Store(lang, id, Slug.From(name, "store"));
}
