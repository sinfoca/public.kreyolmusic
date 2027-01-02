using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Legal;

/// <summary>/{lang}/privacy-policy. The text is in Privacy/_{lang}.cshtml, one file per language. A lawyer approved the
/// English and French; the others are translations. When a text changes, change legal.privacy.updated too.</summary>
public sealed class PrivacyModel : SitePageModel
{
    public IActionResult OnGet()
    {
        if (RouteLang is null) return Redirect(SiteUrls.PrivacyPolicy(HttpContext.CurrentLang()));
        var meta = new PageMeta
        {
            Title = T("legal.privacy.title") + " | Kreyol Music",
            Description = T("legal.privacy.title") + " - Kreyol Music, Inc.",
            CanonicalPath = SiteUrls.PrivacyPolicy(Lang),
        };
        AddLanguageAlternates(meta, SiteUrls.PrivacyPolicy);
        Meta = meta;
        return Page();
    }
}
