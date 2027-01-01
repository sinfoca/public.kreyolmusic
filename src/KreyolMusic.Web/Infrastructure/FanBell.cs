using KreyolMusic.Core.Alerts;
using KreyolMusic.Core.Social;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>What the header needs on every page of a signed-in fan, and the question under their first posts.</summary>
public sealed class FanBell(IFanConnectionStore store, IAlertStore alerts, TimeProvider time, ILogger<FanBell> log)
{
    /// <summary>TempData key: the fan has just posted in the community, so this page may ask about emails.</summary>
    public const string PostedKey = "social.posted";
    /// <summary>TempData key: the number of the comment that has just gone live without waiting.</summary>
    public const string LiveKey = "social.live";

    /// <summary>How many lines are new. The header also stands on error pages, so a problem here only leaves the number out.</summary>
    public async Task<int> CountAsync(Guid memberId, CancellationToken ct)
    {
        try { return await store.CountUnseenAsync(memberId, ct); }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            log.LogWarning(e, "The number on the bell could not be read");
            return 0;
        }
    }

    /// <summary>"Email me when someone answers?", once emails are switched on, and only until the fan says yes or no.</summary>
    public async Task<EmailAsk?> AfterPostAsync(Guid memberId, string lang, string back, CancellationToken ct)
    {
        if (await alerts.GetPreferencesAsync(memberId, ct) is { Replies: true } or { RepliesAnswered: true }) return null;
        var s = await alerts.GetSettingsAsync(time.GetUtcNow(), ct);
        return s.IsOpen ? new EmailAsk(lang, EmailList.Replies, false, s.MailingAddress!, back) : null;
    }
}
