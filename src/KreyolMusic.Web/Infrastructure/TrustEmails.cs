using System.Net;
using KreyolMusic.Core.Email;
using KreyolMusic.Core.Market;
using KreyolMusic.Core.Routing;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>Tells owners and reviewers, in their language, what the team decided about a badge, a review or a report, and
/// tells the team when something needs it. A failed email never undoes the decision.</summary>
public sealed class TrustEmails(IEmailSender email, EmailLinks links, AboutOptions about, ILogger<TrustEmails> log)
{
    public static class Kind
    {
        public const string Given = "given", Ask = "ask", Refused = "refused", Gone = "gone", CaseAsk = "caseask", Notice = "notice",
            Suspended = "suspended", NewReview = "newreview", Kept = "kept", Won = "won", Shown = "shown", ReviewRefused = "reviewrefused",
            ReviewRemoved = "reviewremoved", Proof = "proof";
    }

    /// <summary>detail: words from the team, or a rule, shown under the text. False when it couldn't be sent.</summary>
    public async Task<bool> SendAsync(string kind, Contact to, string storeName, Func<string, string> path, string? detail = null, CancellationToken ct = default) =>
        await TryAsync(Build(kind, to, storeName, SiteUrls.Absolute(links.BaseUrl, path(to.Lang)), about.ContactEmail, detail), kind, ct);

    /// <summary>A short note to the site's own address: something new waits at /admin/business.</summary>
    public async Task TellTeamAsync(string what, string storeName, string adminPath, CancellationToken ct = default)
    {
        var url = SiteUrls.Absolute(links.BaseUrl, adminPath);
        await TryAsync(new EmailMessage(about.ContactEmail, $"{what}: {OneLine(storeName)}", $"<p>{Html(what)}: {Html(storeName)}</p><p><a href=\"{Html(url)}\">{Html(url)}</a></p>",
            $"{what}: {storeName}\n\n{url}"), "team", ct);
    }

    public static EmailMessage Build(string kind, Contact to, string storeName, string url, string contactEmail, string? detail)
    {
        string T(string key, params object[] args) => UiText.Format(to.Lang, key, args);
        var subject = T($"trust.mail.{kind}.subject", storeName);
        var body = T($"trust.mail.{kind}.text", storeName);
        var write = T("trust.mail.write", contactEmail);
        var text = $"{subject}\n\n{body}\n\n{(detail is null ? "" : detail + "\n\n")}{T("trust.mail.open")}: {url}\n\n{write}\n\nKreyol Music";
        var html = $"""
            <div style="font-family:Arial,Helvetica,sans-serif;max-width:480px;margin:0 auto;color:#14213d">
              <p style="font-size:20px;font-weight:bold">{Html(subject)}</p>
              <p style="font-size:16px">{Html(body)}</p>
              {(detail is null ? "" : $"<p style=\"font-size:16px;padding:12px 14px;border-left:4px solid #e28c24;background:#f7f8fc\">{Html(detail)}</p>")}
              <p><a href="{Html(url)}" style="display:inline-block;padding:12px 22px;border-radius:8px;background:#14213d;color:#ffffff;text-decoration:none;font-weight:bold">{Html(T("trust.mail.open"))}</a></p>
              <p style="font-size:13px;color:#555">{Html(write)}</p>
              <p style="font-size:13px;color:#555">Kreyol Music</p>
            </div>
            """;
        return new EmailMessage(to.Email, OneLine(subject), html, text);
    }

    private async Task<bool> TryAsync(EmailMessage message, string kind, CancellationToken ct)
    {
        try
        {
            await email.SendAsync(message, ct);
            return true;
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            log.LogWarning(e, "The \"{Kind}\" email about a business could not be sent", kind);
            return false;
        }
    }

    private static string OneLine(string s) => string.Join(' ', s.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries));
    private static string Html(string s) => WebUtility.HtmlEncode(s).Replace("\n", "<br>");
}
