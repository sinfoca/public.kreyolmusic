using KreyolMusic.Core.Alerts;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>What a fan is shown when asked for an email. It names the sender, its mailing address and the right to stop,
/// as Canada's anti-spam law wants, and is stored word for word with their answer.</summary>
public sealed record EmailAsk(string Lang, string List, bool IsOn, string MailingAddress, string Back)
{
    public string Question => UiText.Get(Lang, List switch
    {
        EmailList.Weekly => "emails.askWeekly", EmailList.Replies => "emails.askReplies", _ => "emails.askAlerts",
    });
    public string SmallPrint => UiText.Format(Lang, "emails.smallPrint", string.Join(", ",
        MailingAddress.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)));
    public string Wording => Question + " " + SmallPrint;

    /// <summary>The question to show under a Follow button: only to a fan who follows, isn't getting alerts yet, and
    /// once emails are switched on. Null: don't ask.</summary>
    public static async Task<EmailAsk?> AfterFollowAsync(IAlertStore store, Guid? memberId, bool following, string lang, string back,
        DateTimeOffset now, CancellationToken ct)
    {
        if (memberId is not { } id || !following || (await store.GetPreferencesAsync(id, ct)).Alerts) return null;
        var s = await store.GetSettingsAsync(now, ct);
        return s.IsOpen ? new EmailAsk(lang, EmailList.Alerts, false, s.MailingAddress!, back) : null;
    }
}
