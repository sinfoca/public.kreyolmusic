using KreyolMusic.Core.Content;
using KreyolMusic.Core.Routing;
using KreyolMusic.Core.Translation;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Contributors;

/// <summary>One contributor: /{lang}/contributors/{profile id}/{slug}, with their published articles
/// (?page=2…). A wrong slug gets a 301; the live site's /contributors/{id} (no language) gets a 302.</summary>
public sealed class ProfileModel(IContributorRepository contributors, SiteRegistry sites, StorageOptions storage,
    ITranslationStore translations)
    : SitePageModel
{
    [BindProperty(SupportsGet = true)] public Guid Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? Slug { get; set; }
    public int PageNumber { get; private set; } = 1;

    public Contributor Contributor { get; private set; } = null!;
    public NewsPage Articles { get; private set; } = null!;
    public IReadOnlyList<Site> Sites { get; private set; } = [];

    public string PageUrl(int page) =>
        SiteUrls.Contributor(Lang, Contributor.ProfileId, Contributor.Slug) + (page > 1 ? $"?page={page}" : "");

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var langless = !Languages.IsSupported(RouteLang);
        var contributor = await contributors.GetContributorAsync(Id, ct);
        if (contributor is null) return NotFound();

        var canonicalPath = SiteUrls.Contributor(Lang, contributor.ProfileId, contributor.Slug);
        if (langless) return Redirect(canonicalPath);
        if (!string.Equals(Request.Path.Value, canonicalPath, StringComparison.Ordinal))
            return RedirectPermanent(canonicalPath + Request.QueryString);
        // One address per page: ?page=1 and broken page numbers drop the parameter.
        if (Request.Query.TryGetValue("page", out var rawPage))
        {
            if (!int.TryParse(rawPage, System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out var page) || page < 2)
                return RedirectPermanent(canonicalPath);
            PageNumber = page;
        }

        Contributor = contributor = (await translations.InLanguageAsync([contributor], Lang, ct))[0];
        Articles = await contributors.GetArticlesAsync(contributor.ProfileId, Lang, PageNumber, Core.Content.Contributors.PageSize, ct);
        if (PageNumber > 1 && Articles.Items.Count == 0) return NotFound();
        Sites = await sites.AllAsync(ct);

        var image = MediaUrls.ResolveFromStorage(storage, contributor.AvatarUrl);
        var meta = new PageMeta
        {
            Title = $"{contributor.Name} | {T("contributors.title")} | Kreyol Music",
            Description = TextSummary.Describe(contributor.ShownBio, null) ?? T("contributors.lead"),
            CanonicalPath = PageUrl(PageNumber),
            OgType = "profile",
            ImageUrl = image,
            ImageAlt = image is null ? null : contributor.Name,
            JsonLd = JsonLd.ProfilePage(contributor, SiteUrls.Absolute(storage.SiteBaseUrl, canonicalPath), image),
        };
        AddLanguageAlternates(meta, l => SiteUrls.Contributor(l, contributor.ProfileId, contributor.Slug)
            + (PageNumber > 1 ? $"?page={PageNumber}" : ""));
        Meta = meta;
        return Page();
    }
}
