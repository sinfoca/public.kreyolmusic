using System.Globalization;
using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin/contests/{id} (owners only): the rules to read before publishing, the texts and pictures to post, and the
/// winners once the contest was drawn.</summary>
public sealed class ContestModel(CurrentAdmin current, IContestStore contests, ContestService service, ContestEmails emails,
    TimeProvider time) : AdminPageModel(current)
{
    protected override bool RequiresOwner => true;

    [BindProperty(SupportsGet = true, Name = "id")] public long Id { get; set; }

    public Contest Item { get; private set; } = null!;
    public ContestPhase Phase { get; private set; }
    public DateTimeOffset Now { get; } = time.GetUtcNow();
    public IReadOnlyList<ContestWinner> Winners { get; private set; } = [];
    public string PublicUrl(string lang) => HttpContext.Origin() + SiteUrls.Contest(lang, Id, Item.Slug(lang));
    public string Rules(string lang) => Item.Rules(lang) ?? ContestText.Rules(Item, lang);
    public bool NeedsRegistration => Item.Countries.Contains("US") && Item.TotalValue > ContestText.RegistrationLimit;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await contests.AdminGetAsync(Admin.UserId, Id, ct) is not { } c) return NotFound();
        // The worker does this too; whoever opens the page first after the closing sees the winners right away.
        if (c is { Status: "published", DrawnAt: null } && c.ClosesAt <= Now)
        {
            await emails.DrawDueAsync(ct);
            c = (await contests.AdminGetAsync(Admin.UserId, Id, ct))!;
        }
        (Item, Phase, Title) = (c, c.Phase(Now), c.TitleEn);
        if (c.DrawnAt is not null) Winners = await contests.WinnersAsync(Admin.UserId, Id, ct);
        return Page();
    }

    /// <summary>The picture to post, for drafts too (the public address only shows published contests).</summary>
    public async Task<IActionResult> OnGetPictureAsync(string? text, string? shape, CancellationToken ct)
    {
        if (text is not ("en" or "fr") || !ContestPicture.Shapes.Contains(shape)) return NotFound();
        if (await contests.AdminGetAsync(Admin.UserId, Id, ct) is not { } c) return NotFound();
        return File(await ContestPicture.CreateAsync(contests, c, text, shape!, ct), "image/png");
    }

    public Task<IActionResult> OnPostPublishAsync(bool read, string? version, CancellationToken ct) => ActAsync(async c =>
    {
        if (!read) return "Not published: read the rules in both languages, then check the box.";
        if (!DateTimeOffset.TryParse(version, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at)) return "Not published.";
        return await service.PublishAsync(Admin, c, at, ContestText.Rules(c, "en"), ContestText.Rules(c, "fr"), HttpContext.ClientIp(), ct) switch
        {
            "ok" => "Published. The texts and pictures to post are below.",
            "changed" => "Not published: the contest changed since you opened this page. Read the rules again.",
            "invalid" => "Not published: the closing date has passed. Edit the dates first.",
            _ => "Not published.",
        };
    }, ct);

    public Task<IActionResult> OnPostDraftAsync(CancellationToken ct) => ActAsync(async c =>
        await service.SetStatusAsync(Admin, c, "draft", HttpContext.ClientIp(), ct) == "ok"
            ? "Taken off the site. You can edit it again." : "Not changed: a fan already entered, so the contest can only be cancelled.", ct);

    public Task<IActionResult> OnPostCancelAsync(CancellationToken ct) => ActAsync(async c =>
        await service.SetStatusAsync(Admin, c, "cancelled", HttpContext.ClientIp(), ct) == "ok" ? "Cancelled. The page tells fans so." : "Not cancelled.", ct);

    public async Task<IActionResult> OnPostDeleteAsync(CancellationToken ct)
    {
        if (await contests.AdminGetAsync(Admin.UserId, Id, ct) is not { } c) return NotFound();
        var deleted = await service.SetStatusAsync(Admin, c, "deleted", HttpContext.ClientIp(), ct) == "ok";
        SetFlash(deleted ? "Draft deleted." : "Not deleted: only drafts can be deleted.");
        return Redirect(deleted ? "/admin/contests" : $"/admin/contests/{Id}");
    }

    public Task<IActionResult> OnPostNotifyAsync(CancellationToken ct) => ActAsync(async c =>
    {
        var (sent, failed) = await emails.NotifyAsync(Admin.UserId, c, ct);
        return $"Emails sent: {sent}." + (failed > 0 ? $" Not sent: {failed}. Press the button again to retry." : "");
    }, ct);

    public Task<IActionResult> OnPostReplaceAsync(Guid winner, CancellationToken ct) => ActAsync(async c =>
        await service.ReplaceAsync(Admin, c, winner, HttpContext.ClientIp(), ct) switch
        {
            "ok" => "Another entry was drawn. Check it, then send the email.",
            "none" => "Nobody else is left to draw.",
            _ => "Not changed.",
        }, ct);

    public Task<IActionResult> OnPostSentAsync(Guid winner, CancellationToken ct) => ActAsync(async c =>
        await service.MarkSentAsync(Admin, c, winner, HttpContext.ClientIp(), ct) == "ok" ? "Marked as sent. The address was deleted." : "Not changed.", ct);

    private async Task<IActionResult> ActAsync(Func<Contest, Task<string>> act, CancellationToken ct)
    {
        if (await contests.AdminGetAsync(Admin.UserId, Id, ct) is not { } c) return NotFound();
        SetFlash(await act(c));
        return Redirect($"/admin/contests/{Id}");
    }

    public (string Label, string Css) State(ContestWinner w) => w.Status switch
    {
        "drawn" => ("Not told yet", "pending"),
        "notified" when Now >= w.ClaimBy => ("No answer in time", "removed"),
        "notified" => ($"Waiting for the answer until {ContestText.Moment(w.ClaimBy!.Value, "en")}", "pending"),
        "claimed" => (w.Address is not null ? "Right answer, ready to ship" : "Right answer, write to them", "live"),
        "sent" => ("Prize sent", "live"),
        "lost" => ("Wrong answer", "removed"),
        _ => ("Replaced", "offline"),
    };
}
