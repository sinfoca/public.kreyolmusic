using KreyolMusic.Core.Alerts;
using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace KreyolMusic.Web.Pages.Fans;

/// <summary>/{lang}/account/emails: turns the alerts and the weekly email on or off. The question under a Follow button
/// posts here too and goes back to its page.</summary>
[Authorize]
[EnableRateLimiting("fan-write")]
public sealed class EmailsModel(IAlertStore store, CurrentFan current, TimeProvider time) : SitePageModel
{
    public IReadOnlyList<EmailAsk> Asks { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await current.GetAsync(ct) is not { } me) return Redirect(SiteUrls.SignIn(Lang));
        if (me.Status == MemberStatus.Pending) return Redirect(SiteUrls.Join(Lang));
        var prefs = await store.GetPreferencesAsync(me.MemberId, ct);
        var settings = await store.GetSettingsAsync(time.GetUtcNow(), ct);
        // While emails are switched off nobody is asked, but a fan can still take back an earlier yes.
        Asks = new[] { EmailList.Alerts, EmailList.Weekly }.Where(l => settings.IsOpen || prefs.IsOn(l))
            .Select(l => new EmailAsk(Lang, l, prefs.IsOn(l), settings.MailingAddress ?? "", SiteUrls.AccountEmails(Lang))).ToList();
        Meta = new PageMeta { Title = T("emails.title") + " | Kreyol Music", CanonicalPath = SiteUrls.AccountEmails(Lang), NoIndex = true };
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(string? list, bool on, string? back, CancellationToken ct)
    {
        if (!EmailList.IsValid(list)) return BadRequest();
        var now = time.GetUtcNow();
        var settings = await store.GetSettingsAsync(now, ct);
        var target = SignInModel.SafeReturnUrl(back) ?? SiteUrls.AccountEmails(Lang);
        if (on && !settings.IsOpen) return Redirect(target);
        var wording = on ? new EmailAsk(Lang, list!, false, settings.MailingAddress!, target).Wording : null;
        var ok = await store.SetPreferenceAsync(User.MemberId()!.Value, list!, on, wording, target, HttpContext.ClientIp(), now, ct);
        TempData["site.flash"] = T(!ok ? "artists.followNeedsProfile" : on ? "emails.saidYes" : "emails.saidNo");
        return Redirect(target);
    }
}
