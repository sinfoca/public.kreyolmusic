using KreyolMusic.Core.Content;
using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Market;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Fans;

/// <summary>/{lang}/account/delete: the fan deletes their account, after typing their email to confirm.
/// It can't be undone: comments, threads, reactions, follows and businesses go with it.</summary>
[Authorize]
public sealed class DeleteModel(IFanStore store, IStoreRepository stores, FanCookies cookies, TimeProvider time,
    KreyolMusic.Core.Credits.ICreditStore credits) : SitePageModel
{
    [BindProperty] public string? ConfirmEmail { get; set; }
    public Member Member { get; private set; } = null!;
    public int BusinessCount { get; private set; }
    public int Credits { get; private set; }
    public string? Error { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct) => await LoadAsync(ct) ?? Page();

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (await LoadAsync(ct) is { } stop) return stop;
        if (!string.Equals(ConfirmEmail?.Trim(), Member.Email, StringComparison.OrdinalIgnoreCase))
        {
            Error = T("delete.wrongEmail");
            return Page();
        }
        // Deleting would also delete the suspension, and the same email could join again. They can write to us instead.
        if (Member.Status == MemberStatus.Suspended)
        {
            Error = T("signin.suspended");
            return Page();
        }
        await store.DeleteMemberAsync(Member.MemberId, ct);
        // Kept for security without saying who it was: the account and its email are gone.
        await store.AuditAsync(new AuditEntry("member.delete", null, null, null, null), time.GetUtcNow(), ct);
        cookies.Clear(HttpContext);
        TempData["site.flash"] = T("delete.done");
        return Redirect(SiteUrls.Home(Lang));
    }

    private async Task<IActionResult?> LoadAsync(CancellationToken ct)
    {
        var member = User.MemberId() is { } id ? await store.GetMemberByIdAsync(id, ct) : null;
        if (member is null)
        {
            cookies.Clear(HttpContext);
            return Redirect(SiteUrls.SignIn(Lang));
        }
        Member = member;
        BusinessCount = (await stores.MineAsync(member.MemberId, time.GetUtcNow(), ct)).Count;
        Credits = await credits.BalanceAsync(member.MemberId, time.GetUtcNow(), ct) ?? 0;
        Meta = new PageMeta { Title = T("delete.title") + " | Kreyol Music", CanonicalPath = SiteUrls.AccountDelete(Lang), NoIndex = true };
        return null;
    }
}
