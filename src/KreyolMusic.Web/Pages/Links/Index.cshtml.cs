using KreyolMusic.Core.Alerts;
using KreyolMusic.Core.Radio;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Links;

/// <summary>/{lang}/links: the one link to put in the Instagram, Facebook and YouTube profiles. It brings people from
/// there to the radio, the app and what is new on the site. Not indexed: the home page is what searches should find.</summary>
public sealed class IndexModel(RadioOptions radio, IAlertStore alerts, TimeProvider time, StorageOptions storage) : SitePageModel
{
    private const int NewDays = 30;

    public RadioOptions Radio => radio;
    /// <summary>The latest song, event and story.</summary>
    public IReadOnlyList<NewItem> New { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (RouteLang is null) return Redirect(SiteUrls.Links(HttpContext.CurrentLang()));

        var now = time.GetUtcNow();
        New = await alerts.ListNewAsync(null, Lang, now.AddDays(-NewDays), now, 1, false, ct);
        var meta = new PageMeta
        {
            Title = "Kreyol Music",
            Description = T("footer.tagline"),
            CanonicalPath = SiteUrls.Links(Lang),
            ShareUrl = HttpContext.Origin() + SiteUrls.Links(Lang),
            ImageUrl = MediaUrls.Resolve(storage, storage.DefaultShareImage),
            NoIndex = true,
        };
        AddLanguageAlternates(meta, SiteUrls.Links);
        Meta = meta;
        return Page();
    }
}
