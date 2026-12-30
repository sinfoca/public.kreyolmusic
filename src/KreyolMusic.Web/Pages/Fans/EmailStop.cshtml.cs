using KreyolMusic.Core.Alerts;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Fans;

/// <summary>/{lang}/email/stop/{key}/{list}: the unsubscribe link in alerts and weekly emails. No sign-in: the key is the
/// proof. Opening it changes nothing, because mail scanners open every link; the button does. Mail apps' own Unsubscribe
/// button posts here directly (RFC 8058), so there is no antiforgery token.</summary>
[IgnoreAntiforgeryToken]
public sealed class EmailStopModel(IAlertStore store, TimeProvider time) : SitePageModel
{
    [BindProperty(SupportsGet = true)] public Guid Key { get; set; }
    [BindProperty(SupportsGet = true)] public string List { get; set; } = "";

    /// <summary>Null when the key is unknown.</summary>
    public EmailPreferences? Prefs { get; private set; }

    public async Task OnGetAsync(CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        Prefs = await store.GetPreferencesByKeyAsync(Key, ct);
        Meta = new PageMeta { Title = T("emails.stop") + " | Kreyol Music", CanonicalPath = SiteUrls.AccountEmails(Lang), NoIndex = true };
    }

    public async Task<IActionResult> OnPostAsync(bool all, CancellationToken ct)
    {
        await store.UnsubscribeAsync(Key, all ? EmailList.All : List, HttpContext.ClientIp(), time.GetUtcNow(), ct);
        await OnGetAsync(ct);
        return Page();
    }
}
