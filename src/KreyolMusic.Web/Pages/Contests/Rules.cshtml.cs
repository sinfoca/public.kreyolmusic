using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Contests;

/// <summary>/{lang}/contests/{id}/rules: the rules as they were when the contest was published, in English or French (?text=).</summary>
public sealed class RulesModel(IContestStore contests) : SitePageModel
{
    public Contest Item { get; private set; } = null!;
    public string TextLang { get; private set; } = "en";
    public string Text { get; private set; } = "";

    public async Task<IActionResult> OnGetAsync(long id, string? text, CancellationToken ct)
    {
        if (await contests.GetAsync(id, ct) is not { } c) return NotFound();
        Item = c;
        TextLang = text is "en" or "fr" ? text : ContestLang.For(Lang);
        Text = c.Rules(TextLang) ?? "";
        var meta = new PageMeta { Title = $"{T("contests.rules")}: {c.Title(Lang)} | Kreyol Music", CanonicalPath = SiteUrls.ContestRules(Lang, id) };
        AddLanguageAlternates(meta, l => SiteUrls.ContestRules(l, id));
        Meta = meta;
        return Page();
    }
}
