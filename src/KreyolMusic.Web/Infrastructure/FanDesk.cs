using System.Globalization;
using System.Net;
using KreyolMusic.Core.Admin;
using KreyolMusic.Core.Email;
using KreyolMusic.Core.Market;
using KreyolMusic.Core.Routing;
using KreyolMusic.Core.Social;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>Warns, pauses, suspends or restores a fan for an admin: the change, its line in the admin log, then an email to
/// the fan in their language. A failed email never undoes the change.</summary>
public sealed class FanDesk(IFanAccountStore fans, IAdminStore admins, IFanConnectionStore connections, IEmailSender email, EmailLinks links, AboutOptions about,
    TimeProvider time, ILogger<FanDesk> log)
{
    public async Task<string> ActAsync(AdminUser admin, Guid memberId, string? action, int days, string? reason, bool takeDown,
        IPAddress? ip, CancellationToken ct = default)
    {
        var now = time.GetUtcNow();
        if (await fans.GetAsync(admin.UserId, memberId, now, ct) is not { } fan) return "Not saved: that fan's account is gone.";
        if (action is not (FanAction.Warn or FanAction.Pause or FanAction.Suspend or FanAction.Restore)
            || action == FanAction.Pause && !FanAction.PauseDays.Contains(days)) return "Not saved: choose what to do first.";
        reason = action == FanAction.Restore ? null : TrustRules.Text(reason, FanAction.MaxReason, FanAction.MinReason);
        if (action != FanAction.Restore && reason is null)
            return $"Not saved: write the reason first ({FanAction.MaxReason} characters at most). The fan reads it in the email.";
        DateTimeOffset? until = action == FanAction.Pause ? now.AddDays(days) : null;
        takeDown &= action != FanAction.Restore;

        var result = await fans.ActAsync(admin, memberId, action, reason, until, takeDown, now, ct);
        if (result != "ok") return result switch
        {
            "moderator" => $"Not saved: {fan.Name} is a moderator. An owner has to remove them under Moderators first.",
            "unchanged" => action == FanAction.Restore ? $"{fan.Name} can already post." : $"Not saved: {fan.Name} is already suspended.",
            "not_found" => "Not saved: that fan's account is gone.",
            _ => "Not saved.",
        };
        await admins.LogAsync(admin.UserId, admin.Email, "fan." + action, $"{fan.Name} (member:{memberId})", ip, now, ct);
        var text = action switch
        {
            FanAction.Warn => $"{fan.Name} was warned.",
            FanAction.Pause => $"{fan.Name} can't post until {until:d MMM yyyy}.",
            FanAction.Suspend => $"{fan.Name} is suspended.",
            _ => $"{fan.Name} can post again.",
        };
        if (takeDown) text += " Their posts were taken down.";
        return text + (await TellAsync(fan, action, reason, until, ct) ? " We emailed them." : " The email to them could not be sent.");
    }

    /// <summary>Someone on the team read a live post, or a report, and it stays. kind "fan" is a report about the fan.</summary>
    public async Task<bool> CheckAsync(AdminUser admin, string kind, long id, Guid fanId, IPAddress? ip, CancellationToken ct = default)
    {
        var now = time.GetUtcNow();
        if (await connections.CheckedAsync(admin.UserId, kind, id, fanId, now, ct) != "ok") return false;
        await admins.LogAsync(admin.UserId, admin.Email, "community.checked", kind == "fan" ? $"member:{fanId}" : $"{kind}:{id}", ip, now, ct);
        return true;
    }

    /// <summary>Whether a fan's replies wait: decided by their history, always, or never.</summary>
    public async Task<string> TrustAsync(AdminUser admin, Guid memberId, string? mode, IPAddress? ip, CancellationToken ct = default)
    {
        var now = time.GetUtcNow();
        if (await connections.SetTrustAsync(admin.UserId, memberId, mode, now, ct) != "ok") return "Not saved.";
        await admins.LogAsync(admin.UserId, admin.Email, "fan.trust", $"{mode} (member:{memberId})", ip, now, ct);
        return mode switch
        {
            TrustMode.Always => "Saved. Their replies wait for approval.",
            TrustMode.Never => "Saved. Their replies appear right away.",
            _ => "Saved. Their posts decide.",
        };
    }

    /// <summary>"Reported by 2 fans: Insulting or hateful, Spam or advertising"</summary>
    public static string Reported(ModerationItem p) =>
        $"Reported by {p.Reports} {(p.Reports == 1 ? "fan" : "fans")}: {string.Join(", ", p.Reasons.Select(r => UiText.Get("en", "report." + r)))}";

    private async Task<bool> TellAsync(FanAccount fan, string action, string? reason, DateTimeOffset? until, CancellationToken ct)
    {
        try
        {
            var path = action == FanAction.Restore ? SiteUrls.Community(fan.Lang) : SiteUrls.CommunityGuidelines(fan.Lang);
            await email.SendAsync(Build(fan.Email, fan.Lang, action, reason, until, SiteUrls.Absolute(links.BaseUrl, path), about.ContactEmail), ct);
            return true;
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            log.LogWarning(e, "The \"{Action}\" email to member {MemberId} could not be sent", action, fan.MemberId);
            return false;
        }
    }

    public static EmailMessage Build(string to, string lang, string action, string? reason, DateTimeOffset? until, string url, string contactEmail)
    {
        string T(string key, params object[] args) => UiText.Format(lang, key, args);
        static string Html(string s) => WebUtility.HtmlEncode(s).Replace("\n", "<br>");
        var subject = T($"fan.mail.{action}.subject");
        // The hour too: the pause ends at that minute, which can be the day before for the fan.
        var date = until?.UtcDateTime.ToString("d MMMM yyyy, HH:mm", CultureInfo.GetCultureInfo(lang)) + " UTC";
        var body = until is null ? T($"fan.mail.{action}.text") : T($"fan.mail.{action}.text", date);
        var button = T(action == FanAction.Restore ? "trust.mail.open" : "legal.guidelines.title");
        var write = T("trust.mail.write", contactEmail);
        var why = reason is null ? "" : $"{T("fan.mail.reason")}\n{reason}\n\n";
        var html = $"""
            <div style="font-family:Arial,Helvetica,sans-serif;max-width:480px;margin:0 auto;color:#14213d">
              <p style="font-size:20px;font-weight:bold">{Html(subject)}</p>
              <p style="font-size:16px">{Html(body)}</p>
              {(reason is null ? "" : $"<p style=\"font-size:16px;padding:12px 14px;border-left:4px solid #e28c24;background:#f7f8fc\"><strong>{Html(T("fan.mail.reason"))}</strong><br>{Html(reason)}</p>")}
              <p><a href="{Html(url)}" style="display:inline-block;padding:12px 22px;border-radius:8px;background:#14213d;color:#ffffff;text-decoration:none;font-weight:bold">{Html(button)}</a></p>
              <p style="font-size:13px;color:#555">{Html(write)}</p>
              <p style="font-size:13px;color:#555">Kreyol Music</p>
            </div>
            """;
        return new EmailMessage(to, subject, html, $"{subject}\n\n{body}\n\n{why}{button}: {url}\n\n{write}\n\nKreyol Music");
    }
}
