using KreyolMusic.Core.Admin;
using KreyolMusic.Core.Alerts;
using KreyolMusic.Core.Email;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin/emails (owners only): switches the alerts and the weekly email on or off for the whole site, with the
/// mailing address they must carry, and sends the owner a sample.</summary>
public sealed class EmailsModel(CurrentAdmin current, IAlertStore store, FanEmails emails, IEmailSender sender, EmailLinks links,
    IAdminStore admins, TimeProvider time, ILogger<EmailsModel> log) : AdminPageModel(current)
{
    protected override bool RequiresOwner => true;

    public EmailSettings Settings { get; private set; } = null!;
    public string LinksOpen => links.BaseUrl;

    public async Task OnGetAsync(CancellationToken ct)
    {
        Title = "Emails to fans";
        Settings = await store.GetSettingsAsync(time.GetUtcNow(), ct);
    }

    public async Task<IActionResult> OnPostAsync(bool enabled, string? address, int cap, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var outcome = ModelState.IsValid ? await store.SaveSettingsAsync(Admin.UserId, enabled, address, cap, now, ct) : "invalid";
        if (outcome == "ok")
            await admins.LogAsync(Admin.UserId, Admin.Email, "email.settings", $"{(enabled ? "on" : "off")}, {cap} a day", HttpContext.ClientIp(), now, ct);
        SetFlash(outcome switch
        {
            "ok" => enabled ? "Saved. Fans can now ask for emails." : "Saved. No emails are sent to fans.",
            "invalid" => "Not saved: emails need a full mailing address (300 letters at most) and a daily limit from 0 to 100000.",
            _ => "Not saved.",
        });
        return Redirect("/admin/emails");
    }

    public async Task<IActionResult> OnPostSampleAsync(string? list, CancellationToken ct)
    {
        if (!EmailList.IsValid(list)) return BadRequest();
        var address = (await store.GetSettingsAsync(time.GetUtcNow(), ct)).MailingAddress ?? "(your mailing address goes here)";
        try
        {
            if (await emails.SampleAsync(list!, Admin.Email, address, ct) is not { } message)
            {
                SetFlash("Nothing was sent: there was nothing new on the site in the last 7 days.");
                return Redirect("/admin/emails");
            }
            await sender.SendAsync(message with { Subject = "[Sample] " + message.Subject }, ct);
            SetFlash($"Sent to {Admin.Email}. It can take a minute.");
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            log.LogWarning(e, "The sample email could not be sent");
            SetFlash("The sample could not be sent. Check the email service (Resend).");
        }
        return Redirect("/admin/emails");
    }
}
