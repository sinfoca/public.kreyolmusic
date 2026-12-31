using System.Globalization;
using KreyolMusic.Core.Admin;
using KreyolMusic.Core.Market;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>Shared by the Business tabs: how many things wait in each, and the way back after a decision.</summary>
public abstract class BusinessTabModel(CurrentAdmin current, ITrustStore trust, TimeProvider time) : AdminPageModel(current)
{
    protected override string? RequiredSection => AdminSections.Business;
    protected ITrustStore Trust => trust;
    protected DateTimeOffset Now => time.GetUtcNow();
    public TrustCounts Counts { get; private set; } = TrustCounts.None;
    /// <summary>The refusal of the last action, shown in red.</summary>
    public string? Problem { get; private set; }

    protected async Task LoadCountsAsync(CancellationToken ct)
    {
        Title = "Business";
        Problem = TempData["admin.problem"] as string;
        Counts = await trust.CountsAsync(Admin.UserId, Now, ct);
    }

    protected IActionResult Back(string path, TrustDesk.Answer answer)
    {
        if (answer.Ok) SetFlash(answer.Text);
        else TempData["admin.problem"] = answer.Text;
        return Redirect(path);
    }

    /// <summary>The time a form carries, to notice that something changed since the admin opened the page.</summary>
    public static string Stamp(DateTimeOffset at) => at.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
    protected static DateTimeOffset Seen(string? stamp) => DateTimeOffset.TryParse(stamp, CultureInfo.InvariantCulture,
        DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at) ? at : default;

    public static string Day(DateTimeOffset at) => TrustText.Day(at, "en");
    public static string Rule(string rule) => UiText.Get("en", "trust.rule." + rule);
}

/// <summary>/admin/business/badges: requests for the badge, badges hidden after a change, and the businesses that have one.</summary>
public sealed class BusinessBadgesModel(CurrentAdmin current, ITrustStore trust, TrustDesk desk, BusinessCatalog catalog, TimeProvider time)
    : BusinessTabModel(current, trust, time)
{
    public IReadOnlyList<BadgeRequest> Requests { get; private set; } = [];
    public IReadOnlyList<BadgeHolder> Badges { get; private set; } = [];
    public IReadOnlyList<BusinessCategory> Categories { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken ct)
    {
        await LoadCountsAsync(ct);
        Requests = await Trust.RequestsAsync(Admin.UserId, ct);
        Badges = await Trust.BadgesAsync(Admin.UserId, Now, ct);
        Categories = await catalog.AllAsync(ct);
    }

    public async Task<IActionResult> OnPostDecideAsync(long id, string? seen, string act, string[] done, string? note, string? message, CancellationToken ct) =>
        Back("/admin/business/badges", await desk.DecideRequestAsync(Admin, id, Seen(seen), act, done, note, message, HttpContext.ClientIp(), ct));

    public async Task<IActionResult> OnPostBadgeAsync(long id, bool keep, CancellationToken ct) =>
        Back("/admin/business/badges", await desk.SetBadgeAsync(Admin, id, keep, HttpContext.ClientIp(), ct));
}

/// <summary>/admin/business/reports: what members reported about each business, and what to do about it.</summary>
public sealed class BusinessReportsModel(CurrentAdmin current, ITrustStore trust, TrustDesk desk, BusinessCatalog catalog, TimeProvider time)
    : BusinessTabModel(current, trust, time)
{
    public IReadOnlyList<TrustCase> Cases { get; private set; } = [];
    public ILookup<long, StoreReport> Reports { get; private set; } = Array.Empty<StoreReport>().ToLookup(r => r.StoreId);
    public IReadOnlyList<TrustEvent> Events { get; private set; } = [];
    public IReadOnlyList<BusinessCategory> Categories { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken ct)
    {
        await LoadCountsAsync(ct);
        Cases = await Trust.CasesAsync(Admin.UserId, Now, ct);
        Reports = (await Trust.ReportsAsync(Admin.UserId, ct)).ToLookup(r => r.StoreId);
        Events = await Trust.EventsAsync(Admin.UserId, 30, ct);
        Categories = await catalog.AllAsync(ct);
    }

    public async Task<IActionResult> OnPostActAsync(long id, string act, string? text, long last, bool tell, CancellationToken ct) =>
        Back("/admin/business/reports", await desk.ActOnCaseAsync(Admin, id, act, text, last, tell, HttpContext.ClientIp(), ct));

    public static string EventText(TrustEvent e) => e.Action switch
    {
        "badge.give" => "Badge given", "badge.ask" => "Asked the owner for more", "badge.refuse" => "Badge refused",
        "badge.resume" => "Badge shown again", "badge.remove" => "Badge removed", "report.ask" => "Asked the owner",
        "report.notice" => "Notice put on the listing", "report.unnotice" => "Notice removed", "report.suspend" => "Listing suspended",
        "report.close" => "Reports closed", "review.show" => "Review approved", "review.refuse" => "Review refused", "review.keep" => "Review kept",
        "review.ask" => "Asked the reviewer for proof", "review.remove" => "Review removed", "review.unreply" => "Owner's reply removed",
        _ => e.Action,
    } + (e.Note is null ? "" : ": " + (ReviewRule.IsValid(e.Note) ? Rule(e.Note) : e.Note));
}

/// <summary>/admin/business/reviews: reviews to read before they appear, those an owner asked to check, and the latest on the site.</summary>
public sealed class BusinessReviewsModel(CurrentAdmin current, ITrustStore trust, TrustDesk desk, TimeProvider time)
    : BusinessTabModel(current, trust, time)
{
    public IReadOnlyList<AdminReview> Waiting { get; private set; } = [];
    public IReadOnlyList<AdminReview> Disputes { get; private set; } = [];
    public IReadOnlyList<AdminReview> Shown { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken ct)
    {
        await LoadCountsAsync(ct);
        Waiting = await Trust.AdminReviewsAsync(Admin.UserId, "waiting", null, 200, ct);
        Disputes = await Trust.AdminReviewsAsync(Admin.UserId, "disputes", null, 200, ct);
        Shown = await Trust.AdminReviewsAsync(Admin.UserId, "shown", null, 50, ct);
    }

    public async Task<IActionResult> OnPostDecideAsync(long id, string? seen, string act, bool receipt, string? reason, CancellationToken ct) =>
        Back("/admin/business/reviews", await desk.DecideReviewAsync(Admin, id, Seen(seen), act, receipt, reason, HttpContext.ClientIp(), ct));
}
