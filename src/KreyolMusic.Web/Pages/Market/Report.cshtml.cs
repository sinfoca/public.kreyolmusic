using KreyolMusic.Core.Content;
using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Market;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace KreyolMusic.Web.Pages.Market;

/// <summary>/{lang}/marketplace/{id}/report/new[?review=]: a member tells the team about a problem with a business, or with
/// one of its reviews. Only the team sees it.</summary>
[Authorize]
[EnableRateLimiting("fan-write")]
[RequestSizeLimit(TrustUploads.MaxRequest)]
public sealed class ReportModel(IStoreRepository stores, ITrustStore trust, IFanStore fans, CurrentFan current, TrustEmails emails,
    TimeProvider time) : SitePageModel
{
    [BindProperty] public string? Reason { get; set; }
    [BindProperty] public string? Details { get; set; }
    [BindProperty] public List<IFormFile> Photos { get; set; } = [];
    [BindProperty(SupportsGet = true)] public long? Review { get; set; }

    public Store Store { get; private set; } = null!;
    public bool Sent { get; private set; }
    public string? Error { get; private set; }
    public string StoreUrl => SiteUrls.Store(Lang, Store.StoreId, Slug.From(Store.Name, "store"));

    public async Task<IActionResult> OnGetAsync(long id, bool sent, CancellationToken ct)
    {
        if (await LoadAsync(id, ct) is { } stop) return stop;
        Sent = sent;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(long id, CancellationToken ct)
    {
        if (await LoadAsync(id, ct) is { } stop) return stop;
        var reason = Review is not null ? ReportReason.Review : Reason;
        var details = TrustRules.Text(Details, TrustRules.MaxDetails);
        var files = new List<PrivateFile>();
        var sent = Photos.Where(f => f.Length > 0).ToList();
        var filesOk = sent.Count <= TrustRules.MaxReportFiles;
        foreach (var f in filesOk ? sent : [])
        {
            var (ok, file) = await TrustUploads.ReadAsync(f, allowPdf: false, ct);
            filesOk &= ok;
            if (file is not null) files.Add(file);
        }
        Error = Review is null && (reason is null || !ReportReason.ForBusiness.Contains(reason)) ? T("trust.badReason")
            : details is null ? T("trust.badDetails") : !filesOk ? T("trust.badFile") : null;
        if (Error is not null) return Page();
        var me = User.MemberId()!.Value;
        var now = time.GetUtcNow();
        if (!await trust.ReportAsync(id, me, Review, reason!, details!, files, now, ct))
        {
            Error = T("trust.tooManyReports");
            return Page();
        }
        await fans.AuditAsync(new AuditEntry("store.report", me, null, HttpContext.ClientIp(), HttpContext.UserAgent(), $"store:{id}"), now, ct);
        await emails.TellTeamAsync("New report", Store.Name, "/admin/business/reports", ct);
        return Redirect(SiteUrls.StoreReport(Lang, id) + "?sent=true");
    }

    private async Task<IActionResult?> LoadAsync(long id, CancellationToken ct)
    {
        var me = await current.GetAsync(ct);
        if (me is null) return Redirect(SiteUrls.SignIn(Lang));
        if (me.Status == MemberStatus.Pending) return Redirect(SiteUrls.Join(Lang));
        if (me.Status != MemberStatus.Active) return NotFound();
        if (await stores.GetAsync(id, time.GetUtcNow(), ct) is not { IsListed: true } store) return NotFound();
        Store = store;
        Meta = new PageMeta { Title = $"{T("trust.report")} | {store.Name} | Kreyol Music", CanonicalPath = SiteUrls.StoreReport(Lang, id), NoIndex = true };
        return null;
    }
}
