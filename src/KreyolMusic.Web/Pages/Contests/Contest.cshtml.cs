using KreyolMusic.Core.Alerts;
using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Contests;

/// <summary>/{lang}/contests/{id}/{slug}: a contest's prizes, the form to enter, how winners are chosen, and who won.</summary>
public sealed class ContestModel(IContestStore contests, CurrentFan current, IFanStore fans, IAlertStore alerts,
    TimeProvider time) : SitePageModel
{
    public const string FlashKey = "contest_flash";

    public Contest Item { get; private set; } = null!;
    public ContestPhase Phase { get; private set; }
    public ContestEntry? Mine { get; private set; }
    public Member? Fan { get; private set; }
    public string? Country { get; private set; }
    public IReadOnlyList<ContestWinnerName> Winners { get; private set; } = [];
    /// <summary>The weekly email, offered apart from the entry: it changes nothing to the chances.</summary>
    public EmailAsk? WeeklyAsk { get; private set; }
    public string PagePath { get; private set; } = "";
    public string ShareUrl { get; private set; } = "";
    public string? Error => TempData[FlashKey] as string;

    public async Task<IActionResult> OnGetAsync(long id, string? slug, CancellationToken ct)
    {
        if (await contests.GetAsync(id, ct) is not { } c) return NotFound();
        PagePath = SiteUrls.Contest(Lang, id, c.Slug(Lang));
        if (slug != c.Slug(Lang)) return RedirectPermanent(PagePath);
        var now = time.GetUtcNow();
        (Item, Phase) = (c, c.Phase(now));
        Fan = await current.GetAsync(ct);
        if (Fan is not null)
        {
            Mine = await contests.MineAsync(Fan.MemberId, id, ct);
            var home = (await fans.GetLocationAsync(Fan.MemberId, ct)).CountryCode;
            Country = home is not null && c.Countries.Contains(home) ? home : null;
            if (Mine is not null && !(await alerts.GetPreferencesAsync(Fan.MemberId, ct)).IsOn(EmailList.Weekly)
                && await alerts.GetSettingsAsync(now, ct) is { IsOpen: true } s)
                WeeklyAsk = new EmailAsk(Lang, EmailList.Weekly, false, s.MailingAddress!, PagePath);
        }
        if (c.DrawnAt is not null) Winners = await contests.WinnerNamesAsync(id, ct);
        ShareUrl = HttpContext.Origin() + PagePath;
        var picture = ContestLang.For(Lang);
        var (width, height) = ContestPicture.Size("wide");
        var meta = new PageMeta
        {
            Title = c.Title(Lang) + " | Kreyol Music",
            Description = TextSummary.Describe(c.Intro(Lang), T("contests.lead")),
            CanonicalPath = PagePath,
            ShareUrl = ShareUrl,
            ImageUrl = HttpContext.Origin() + SiteUrls.ContestPicture(id, picture, "wide", c.UpdatedAt),
            ImageSize = (width, height),
            NoIndex = Phase == ContestPhase.Cancelled,
        };
        AddLanguageAlternates(meta, l => SiteUrls.Contest(l, id, c.Slug(l)));
        Meta = meta;
        return Page();
    }
}
