using KreyolMusic.Core.Content;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Cultures;

/// <summary>Every culture in one place: /{lang}/cultures (the live site's /cultures redirects here).
/// Each culture shows its description, languages and what the site has for it.</summary>
public sealed class IndexModel(ICultureRepository cultures, TimeProvider time) : SitePageModel
{
    public IReadOnlyList<CultureProfile> Items { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        // Without a language the choice comes from the cookie or browser, so it can't be permanent.
        if (!Languages.IsSupported(RouteLang)) return Redirect(SiteUrls.Cultures(Lang));

        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        Items = await cultures.GetCulturesAsync(Lang, today, ct);

        var meta = new PageMeta
        {
            Title = T("cultures.title") + " | Kreyol Music",
            Description = T("cultures.lead"),
            CanonicalPath = SiteUrls.Cultures(Lang),
        };
        AddLanguageAlternates(meta, SiteUrls.Cultures);
        Meta = meta;
        return Page();
    }
}
