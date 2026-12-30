using System.Net;
using KreyolMusic.Core.Email;
using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Routing;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>Draws the contests that closed, and writes to the winners once an owner checked them.</summary>
public sealed class ContestEmails(IContestStore store, IEmailSender email, EmailLinks links, AboutOptions about, TimeProvider time,
    ILogger<ContestEmails> log)
{
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(500);

    /// <summary>Draws what is due and tells the site's own address, so that someone checks the winners.</summary>
    public async Task<int> DrawDueAsync(CancellationToken ct = default)
    {
        var drawn = await store.DrawDueAsync(time.GetUtcNow(), ct);
        foreach (var c in drawn)
        {
            var url = SiteUrls.Absolute(links.BaseUrl, $"/admin/contests/{c.ContestId}");
            var text = $"The contest \"{c.Title}\" closed, and the site drew {c.Winners} of {c.Entries} entries at random.\n\n"
                + $"Check the winners, then send them their email: {url}\n\nKreyol Music";
            try
            {
                await email.SendAsync(new EmailMessage(about.ContactEmail, $"Contest drawn: {c.Title}", $"<p>{Html(text)}</p>", text), ct);
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                log.LogWarning(e, "The note about contest {ContestId} could not be sent", c.ContestId);
            }
        }
        return drawn.Count;
    }

    /// <summary>Emails every drawn winner who wasn't told yet. The ones that fail stay on the page, to try again.</summary>
    public async Task<(int Sent, int Failed)> NotifyAsync(Guid ownerId, Contest contest, CancellationToken ct = default)
    {
        var (sent, failed) = (0, new List<Guid>());
        var claimBy = time.GetUtcNow().AddDays(ContestText.ClaimDays);
        while (await store.ClaimNotifyAsync(ownerId, contest.ContestId, claimBy, failed, time.GetUtcNow(), ct) is { } w)
        {
            try
            {
                if (sent + failed.Count > 0) await Task.Delay(Pause, ct);
                await email.SendAsync(Build(w, contest, claimBy, links.BaseUrl), ct);
                sent++;
            }
            catch (Exception e)
            {
                failed.Add(w.WinnerId);
                await store.ReleaseNotifyAsync(ownerId, w.WinnerId, CancellationToken.None);
                if (ct.IsCancellationRequested) throw;
                log.LogWarning(e, "The email to winner {WinnerId} could not be sent", w.WinnerId);
            }
        }
        return (sent, failed.Count);
    }

    public static EmailMessage Build(WinnerToTell w, Contest c, DateTimeOffset claimBy, string siteBaseUrl)
    {
        string T(string key, params object[] args) => UiText.Format(w.Lang, key, args);
        var url = SiteUrls.Absolute(siteBaseUrl, SiteUrls.Prize(w.Lang, w.WinnerId));
        var intro = T("contests.mail.intro", c.Title(w.Lang));
        var steps = T("contests.mail.steps", ContestText.Moment(claimBy, w.Lang));
        var safe = T("contests.mail.safe");
        var text = $"{intro}\n\n{steps}\n\n{T("contests.mail.open")}: {url}\n\n{safe}\n\nKreyol Music";
        var html = $"""
            <div style="font-family:Arial,Helvetica,sans-serif;max-width:480px;margin:0 auto;color:#14213d">
              <p style="font-size:20px;font-weight:bold">{Html(intro)}</p>
              <p style="font-size:16px">{Html(steps)}</p>
              <p><a href="{Html(url)}" style="display:inline-block;padding:12px 22px;border-radius:8px;background:#14213d;color:#ffffff;text-decoration:none;font-weight:bold">{Html(T("contests.mail.open"))}</a></p>
              <p style="font-size:13px;color:#555">{Html(safe)}</p>
              <p style="font-size:13px;color:#555">Kreyol Music</p>
            </div>
            """;
        return new EmailMessage(w.Email, T("contests.mail.subject", c.Title(w.Lang)), html, text);
    }

    private static string Html(string s) => WebUtility.HtmlEncode(s).Replace("\n", "<br>");
}

/// <summary>Looks for contests to draw a minute after the site starts, then every 10 minutes.</summary>
public sealed class ContestDrawWorker(IServiceScopeFactory scopes, TimeProvider time, ILogger<ContestDrawWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(1), time, stoppingToken);
            while (true)
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    var drawn = await scope.ServiceProvider.GetRequiredService<ContestEmails>().DrawDueAsync(stoppingToken);
                    if (drawn > 0) log.LogInformation("Drew {Count} contests", drawn);
                }
                catch (Exception e) when (!stoppingToken.IsCancellationRequested)
                {
                    log.LogError(e, "Drawing contests failed; trying again in 10 minutes");
                }
                await Task.Delay(TimeSpan.FromMinutes(10), time, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}
