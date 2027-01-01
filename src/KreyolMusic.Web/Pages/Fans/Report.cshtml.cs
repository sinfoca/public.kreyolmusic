using KreyolMusic.Core.Routing;
using KreyolMusic.Core.Social;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace KreyolMusic.Web.Pages.Fans;

/// <summary>/{lang}/report/{kind}/{id}: a fan tells the team about a comment, a thread or another fan. The report goes to the
/// To check list. Nobody else sees it, and nothing is taken down by itself.</summary>
[Authorize]
[EnableRateLimiting("fan-write")]
public sealed class ReportModel(IFanConnectionStore store, TimeProvider time) : SitePageModel
{
    public const string Comment = "comment", Thread = "thread", Fan = "fan";

    [BindProperty(SupportsGet = true)] public string Kind { get; set; } = "";
    [BindProperty(SupportsGet = true)] public string Id { get; set; } = "";
    public string? Back { get; private set; }
    public ReportSubject Subject { get; private set; } = null!;
    private long _item;
    private Guid? _fan;

    public async Task<IActionResult> OnGetAsync(string? back, CancellationToken ct)
    {
        if (!await LoadAsync(back, ct)) return NotFound();
        Meta = new PageMeta { Title = T("report.title") + " | Kreyol Music", CanonicalPath = SiteUrls.Report(Lang, Kind, Id), NoIndex = true };
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(string? back, string? reason, CancellationToken ct)
    {
        if (!await LoadAsync(back, ct)) return NotFound();
        if (reason is null || !ReportReason.All.Contains(reason)) return BadRequest();
        var sent = await store.ReportAsync(User.MemberId()!.Value, Kind, _item, _fan, reason, time.GetUtcNow(), ct);
        TempData["site.flash"] = T(sent ? "report.done" : "fans.needsProfile");
        return Redirect(Back ?? SiteUrls.Community(Lang));
    }

    private async Task<bool> LoadAsync(string? back, CancellationToken ct)
    {
        Back = SignInModel.SafeReturnUrl(back);
        if (Kind != Fan) { if (!long.TryParse(Id, out _item)) return false; }
        else if (Guid.TryParse(Id, out var fan)) _fan = fan;
        else return false;
        if (await store.ReportSubjectAsync(User.MemberId()!.Value, Kind, _item, _fan, ct) is not { } subject) return false;
        Subject = subject;
        return true;
    }
}
