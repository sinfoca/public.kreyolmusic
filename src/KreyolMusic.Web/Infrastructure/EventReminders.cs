using System.Net;
using KreyolMusic.Core.Content;
using KreyolMusic.Core.Email;
using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Routing;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>Emails the fans who asked for it, the day before an event they said they are going to.</summary>
public sealed class EventReminders(IEventGoingStore going, IEventRepository events, IEmailSender email,
    StorageOptions storage, TimeProvider time, ILogger<EventReminders> log)
{
    private const int MaxFailures = 5;

    /// <summary>The email service allows a few messages a second, and sign-in codes share that limit.</summary>
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(500);

    /// <summary>Sends every reminder that is due and returns how many went out. Ones that fail are tried again next round.</summary>
    public async Task<int> SendDueAsync(CancellationToken ct = default)
    {
        var sent = 0;
        var failed = new List<EventReminder>();
        try
        {
            while (failed.Count < MaxFailures && await going.ClaimReminderAsync(time.GetUtcNow(), ct) is { } reminder)
            {
                try
                {
                    if (await events.GetEventAsync(reminder.EventId, reminder.Lang, ct) is not { } ev) continue;
                    if (sent + failed.Count > 0) await Task.Delay(Pause, ct);
                    await email.SendAsync(Build(reminder.Email, ev, reminder.Lang, storage.SiteBaseUrl), ct);
                    sent++;
                }
                catch (Exception e)
                {
                    failed.Add(reminder);
                    if (ct.IsCancellationRequested) throw;
                    log.LogWarning(e, "The reminder for event {EventId} could not be sent", reminder.EventId);
                }
            }
        }
        finally
        {
            foreach (var f in failed) await going.ReleaseReminderAsync(f, CancellationToken.None);
        }
        return sent;
    }

    public static EmailMessage Build(string to, Event ev, string lang, string siteBaseUrl)
    {
        string T(string key) => UiText.Get(lang, key);
        var url = SiteUrls.Absolute(siteBaseUrl, SiteUrls.Event(lang, ev.EventId, ev.SlugFor(lang)));
        var date = EventDates.Format(ev.StartsOn, ev.EndsOn, lang, longMonth: true);
        var place = ev.Place is null ? null : ev.Place.IsOnline ? T("events.online") : ev.Place.FullLine(lang);
        var subject = UiText.Format(lang, "reminder.subject", ev.Title);
        var lines = new[] { ev.Title, date, place }.OfType<string>().ToArray();
        var text = $"{T("reminder.intro")}\n\n{string.Join("\n", lines)}\n\n{T("reminder.open")}: {url}\n\n{T("reminder.why")}\n\nKreyol Music";
        static string H(string s) => WebUtility.HtmlEncode(s);
        var html = $"""
            <div style="font-family:Arial,Helvetica,sans-serif;max-width:480px;margin:0 auto;color:#14213d">
              <p style="font-size:16px">{H(T("reminder.intro"))}</p>
              <p style="font-size:22px;font-weight:bold;margin:20px 0 8px">{H(ev.Title)}</p>
              <p style="font-size:16px;margin:0 0 20px">{string.Join("<br>", lines.Skip(1).Select(H))}</p>
              <p><a href="{H(url)}" style="display:inline-block;padding:12px 22px;border-radius:8px;background:#14213d;color:#ffffff;text-decoration:none;font-weight:bold">{H(T("reminder.open"))}</a></p>
              <p style="font-size:13px;color:#555">{H(T("reminder.why"))}</p>
              <p style="font-size:13px;color:#555">Kreyol Music</p>
            </div>
            """;
        return new EmailMessage(to, subject, html, text);
    }
}

/// <summary>Looks for due reminders a minute after the site starts, then every 15 minutes.</summary>
public sealed class EventReminderWorker(IServiceScopeFactory scopes, TimeProvider time, ILogger<EventReminderWorker> log)
    : BackgroundService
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
                    var sent = await scope.ServiceProvider.GetRequiredService<EventReminders>().SendDueAsync(stoppingToken);
                    if (sent > 0) log.LogInformation("Sent {Count} event reminders", sent);
                }
                catch (Exception e) when (!stoppingToken.IsCancellationRequested)
                {
                    log.LogError(e, "Event reminders failed; trying again in 15 minutes");
                }
                await Task.Delay(TimeSpan.FromMinutes(15), time, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}
