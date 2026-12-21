using System.Net;
using KreyolMusic.Core.Email;

namespace KreyolMusic.Core.Fans;

/// <summary>The sign-in code email. English and French are written; other languages fall back to
/// English until the team supplies reviewed translations (see docs/translations.md).</summary>
public static class LoginCodeEmail
{
    private sealed record Copy(string Subject, string Intro, string Expires, string Ignore);

    private static readonly Dictionary<string, Copy> Copies = new()
    {
        ["en"] = new("Your Kreyol Music sign-in code: {0}",
            "Use this code to sign in to Kreyol Music:",
            "It expires in {0} minutes and can be used once.",
            "If you didn't ask for this code, you can ignore this email."),
        ["fr"] = new("Votre code de connexion Kreyol Music : {0}",
            "Utilisez ce code pour vous connecter à Kreyol Music :",
            "Il expire dans {0} minutes et ne peut être utilisé qu'une fois.",
            "Si vous n'avez pas demandé ce code, ignorez ce courriel."),
    };

    public static EmailMessage Build(string to, string code, string lang, TimeSpan lifetime)
    {
        var c = Copies.GetValueOrDefault(lang) ?? Copies["en"];
        var minutes = ((int)lifetime.TotalMinutes).ToString();
        var subject = string.Format(c.Subject, code);
        var expires = string.Format(c.Expires, minutes);
        var text = $"{c.Intro}\n\n{code}\n\n{expires}\n{c.Ignore}\n\nKreyol Music";
        var html = $"""
            <div style="font-family:Arial,Helvetica,sans-serif;max-width:480px;margin:0 auto;color:#14213d">
              <p style="font-size:16px">{WebUtility.HtmlEncode(c.Intro)}</p>
              <p style="font-size:34px;font-weight:bold;letter-spacing:8px;margin:24px 0">{code}</p>
              <p style="font-size:14px">{WebUtility.HtmlEncode(expires)}</p>
              <p style="font-size:13px;color:#555">{WebUtility.HtmlEncode(c.Ignore)}</p>
              <p style="font-size:13px;color:#555">Kreyol Music</p>
            </div>
            """;
        return new EmailMessage(to, subject, html, text);
    }
}
