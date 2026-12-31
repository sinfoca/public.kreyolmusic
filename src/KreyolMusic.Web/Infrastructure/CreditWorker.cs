using System.Net;
using KreyolMusic.Core.Credits;
using KreyolMusic.Core.Email;
using KreyolMusic.Core.Routing;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>Renews listings with credits, and writes to owners a week before their credits run short.</summary>
public sealed class CreditRounds(ICreditStore credits, IEmailSender email, EmailLinks links, TimeProvider time, ILogger<CreditRounds> log)
{
    private const int MaxFailures = 5;
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(500);

    /// <summary>One round: returns how many reminders went out.</summary>
    public async Task<int> RunAsync(CancellationToken ct = default)
    {
        if (await credits.SettleAllAsync(time.GetUtcNow(), ct) is > 0 and var stuck)
            log.LogError("{Count} listings could not be settled; see the database log", stuck);
        var sent = 0;
        var failed = new List<CreditReminder>();
        try
        {
            while (failed.Count < MaxFailures && await credits.ClaimReminderAsync(time.GetUtcNow(), ct) is { } due)
            {
                try
                {
                    if (sent + failed.Count > 0) await Task.Delay(Pause, ct);
                    await email.SendAsync(Build(due, links.BaseUrl), ct);
                    sent++;
                }
                catch (Exception e)
                {
                    failed.Add(due);
                    if (ct.IsCancellationRequested) throw;
                    log.LogWarning(e, "A credit reminder could not be sent");
                }
            }
        }
        finally
        {
            foreach (var f in failed) await credits.ReleaseReminderAsync(f, CancellationToken.None);
        }
        return sent;
    }

    public static EmailMessage Build(CreditReminder due, string siteBaseUrl)
    {
        var lang = due.Lang;
        static string H(string s) => WebUtility.HtmlEncode(s);
        var date = due.RenewsAt.UtcDateTime.ToString("d MMMM yyyy", System.Globalization.CultureInfo.GetCultureInfo(lang));
        var url = SiteUrls.Absolute(siteBaseUrl, SiteUrls.Credits(lang));
        var intro = UiText.Format(lang, "credits.mailText", date, due.Needed, due.Balance);
        var after = UiText.Get(lang, "credits.runOut");
        var open = UiText.Get(lang, "credits.mailOpen");
        var html = $"""
            <div style="font-family:Arial,Helvetica,sans-serif;max-width:480px;margin:0 auto;color:#14213d">
              <p style="font-size:16px;line-height:1.5">{H(intro)}</p>
              <p style="font-size:16px;line-height:1.5">{H(after)}</p>
              <p><a href="{H(url)}" style="display:inline-block;padding:12px 22px;border-radius:8px;background:#14213d;color:#ffffff;text-decoration:none;font-weight:bold">{H(open)}</a></p>
              <p style="font-size:13px;color:#555">Kreyol Music</p>
            </div>
            """;
        return new EmailMessage(due.Email, UiText.Get(lang, "credits.mailSubject"), html, $"{intro}\n\n{after}\n\n{open}: {url}\n\nKreyol Music");
    }
}

/// <summary>Runs CreditRounds three minutes after the site starts, then every 15 minutes.</summary>
public sealed class CreditWorker(IServiceScopeFactory scopes, TimeProvider time, ILogger<CreditWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(3), time, stoppingToken);
            while (true)
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<CreditRounds>().RunAsync(stoppingToken);
                }
                catch (Exception e) when (!stoppingToken.IsCancellationRequested)
                {
                    log.LogError(e, "The credit round failed; trying again in 15 minutes");
                }
                await Task.Delay(TimeSpan.FromMinutes(15), time, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}
