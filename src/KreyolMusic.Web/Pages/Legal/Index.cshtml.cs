using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Legal;

/// <summary>/{lang}/terms-of-use and /{lang}/user-agreements: the texts of the live site, kept with the labels
/// (legal.terms.* and legal.agreements.*). When a text changes, change its date too, in every language: legal.terms.updated, or
/// legal.updated for the agreements.
/// Also /{lang}/community-guidelines (legal.guidelines.*), which has no date.</summary>
public sealed class IndexModel(AboutOptions about) : SitePageModel
{
    public bool IsTerms { get; private set; }
    public bool IsGuidelines { get; private set; }
    public string ContactEmail => about.ContactEmail;
    public string Key => IsTerms ? "legal.terms" : IsGuidelines ? "legal.guidelines" : "legal.agreements";
    public int Sections => IsTerms ? 8 : 6;

    public IActionResult OnGet()
    {
        IsTerms = Request.Path.Value!.EndsWith("/terms-of-use", StringComparison.Ordinal);
        IsGuidelines = Request.Path.Value!.EndsWith("/community-guidelines", StringComparison.Ordinal);
        Func<string, string> url = IsTerms ? SiteUrls.TermsOfUse : IsGuidelines ? SiteUrls.CommunityGuidelines : SiteUrls.UserAgreements;
        if (RouteLang is null) return Redirect(url(HttpContext.CurrentLang())); // the live site's address
        var meta = new PageMeta { Title = T(Key + ".title") + " | Kreyol Music", Description = T(Key + ".1.text"), CanonicalPath = url(Lang) };
        AddLanguageAlternates(meta, url);
        Meta = meta;
        return Page();
    }
}
