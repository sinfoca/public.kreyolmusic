using System.Net;
using KreyolMusic.Core.Email;

namespace KreyolMusic.Core.Admin;

/// <summary>Emails to admins about their account. In English, like the admin.</summary>
public static class AdminEmails
{
    private const string NotYou = "If this wasn't you, tell the site owner right away and choose a new password with \"Forgot your password?\" on the admin sign-in page.";

    public static EmailMessage Reset(string to, string url) => Build(to, "Choose a new Kreyol Music admin password",
        "Someone asked for a new password for your Kreyol Music admin account.", ("Choose a new password", url),
        "The link works once, for 30 minutes. If you didn't ask for it, ignore this email: your password stays the same.");

    public static EmailMessage Invite(string to, string name, string from, string url) => Build(to, "You're invited to the Kreyol Music admin",
        $"Hello {name}, {from} invited you to help manage kreyolmusic.com.", ("Accept the invitation", url),
        "The link works once, for 7 days. You will need an authenticator app on your phone, such as Google Authenticator or Microsoft Authenticator. If you don't know why you got this, ignore it.");

    public static EmailMessage PasswordChanged(string to) => Build(to, "Your Kreyol Music admin password was changed",
        "The password of your Kreyol Music admin account was just changed.", null, NotYou);

    public static EmailMessage TwoFactorSet(string to) => Build(to, "Two-factor sign-in is set up on your Kreyol Music admin account",
        "An authenticator app was just set up for your Kreyol Music admin account. You will need a code from it each time you sign in.", null, NotYou);

    public static EmailMessage TwoFactorCleared(string to) => Build(to, "Two-factor sign-in was reset on your Kreyol Music admin account",
        "An owner reset the two-factor sign-in of your Kreyol Music admin account. You will set up your authenticator app again at your next sign-in.", null, NotYou);

    private static EmailMessage Build(string to, string subject, string intro, (string Label, string Url)? button, string note)
    {
        static string H(string s) => WebUtility.HtmlEncode(s);
        var text = $"{intro}\n\n{(button is { } b ? $"{b.Label}: {b.Url}\n\n" : "")}{note}\n\nKreyol Music";
        var link = button is { } a
            ? $"""<p style="margin:24px 0"><a href="{H(a.Url)}" style="display:inline-block;padding:12px 22px;border-radius:8px;background:#101a59;color:#ffffff;text-decoration:none;font-weight:bold">{H(a.Label)}</a></p>"""
            : "";
        var html = $"""
            <div style="font-family:Arial,Helvetica,sans-serif;max-width:480px;margin:0 auto;color:#14213d">
              <p style="font-size:16px">{H(intro)}</p>
              {link}
              <p style="font-size:13px;color:#555">{H(note)}</p>
              <p style="font-size:13px;color:#555">Kreyol Music</p>
            </div>
            """;
        return new EmailMessage(to, subject, html, text);
    }
}
