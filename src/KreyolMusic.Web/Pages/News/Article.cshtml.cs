using System.Security.Cryptography;
using Ganss.Xss;
using KreyolMusic.Core.Admin;
using KreyolMusic.Core.Content;
using KreyolMusic.Core.Routing;
using KreyolMusic.Core.Social;
using KreyolMusic.Core.Translation;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.News;

/// <summary>/{lang}/news/{id}/{slug}. The id finds the article; a missing or outdated slug,
/// or the legacy /news/{id} form, gets a 301 to the canonical address.</summary>
public sealed class ArticleModel(
    IContentRepository content,
    SiteRegistry sites,
    HtmlSanitizer sanitizer,
    StorageOptions storage,
    SocialBlockLoader socialLoader,
    NewsCategories taxonomy,
    IContributorRepository contributors,
    IArticleViews views,
    MoreLikeThis moreLikeThis,
    ITranslationStore translations,
    AdsOptions ads,
    TimeProvider time,
    ILogger<ArticleModel> log) : SitePageModel
{
    [BindProperty(SupportsGet = true)] public long Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? Slug { get; set; }

    public Article Article { get; private set; } = null!;
    public Site? Site { get; private set; }
    public string SafeBody { get; private set; } = "";

    /// <summary>The body, cut where an ad goes, and whether one follows the article.</summary>
    public AdPlan Ads { get; private set; } = null!;

    /// <summary>The short description's sanitized HTML, or null when it has no text.</summary>
    public string? SafeSummary { get; private set; }
    public SocialBlock Social { get; private set; } = null!;
    public string ShareUrl { get; private set; } = "";
    public IReadOnlyList<MorePick> More { get; private set; } = [];

    /// <summary>The author's contributor profile, when the author has one.</summary>
    public ContributorLink? Author { get; private set; }

    /// <summary>News lists for the article's category and subcategory, when those are active.</summary>
    public string? CategoryUrl { get; private set; }
    public string? SubcategoryUrl { get; private set; }

    /// <summary>The article has no text in the URL's language and is shown in its original one.</summary>
    public bool IsFallback { get; private set; }

    /// <summary>The original's address, when the text shown is an automatic translation.</summary>
    public string? TranslatedFrom { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        // Legacy /news/{id} has no language segment: it always resolves to English.
        var urlLang = Languages.IsSupported(RouteLang) ? RouteLang! : Languages.Default;
        RouteLang = urlLang;

        var article = await content.GetArticleAsync(Id, urlLang, ct);
        if (article is null) return NotFound();

        var canonicalSlug = article.SlugFor(urlLang);
        var requestedPath = Request.Path.Value ?? "";
        var canonicalPath = SiteUrls.Article(urlLang, article.NewsId, canonicalSlug);
        if (!string.Equals(requestedPath, canonicalPath, StringComparison.Ordinal))
            return RedirectPermanent(canonicalPath + Request.QueryString);

        Article = article;
        IsFallback = !article.HasLanguage(urlLang);
        Site = article.SiteId > 0 ? await sites.FindAsync(article.SiteId, ct) : null;
        SafeBody = sanitizer.Sanitize(article.BodyHtml ?? "");
        SafeSummary = TextSummary.SafeHtml(sanitizer, article.Summary);
        Author = await contributors.GetArticleContributorAsync(article.NewsId, ct);
        var listSite = Site?.SiteId ?? SiteUrls.GlobalSiteId;
        var categories = await taxonomy.ForAsync(listSite, urlLang, ct);
        if (article.SubcategoryId is { } subId && NewsTaxonomy.FindSubcategory(categories, subId) is { } sub)
        {
            CategoryUrl = SiteUrls.NewsList(urlLang, listSite, sub.CategoryId);
            SubcategoryUrl = SiteUrls.NewsList(urlLang, listSite, sub.CategoryId, sub.Id);
        }

        // A fallback page is a copy of the original: point search engines at the original.
        var originalPath = SiteUrls.Article(article.OriginalLang, article.NewsId, article.SlugFor(article.OriginalLang));
        if (article.Lang != article.OriginalLang && await translations.IsAutomaticAsync(TranslationKind.News, article.NewsId, article.Lang, ct))
            TranslatedFrom = originalPath;
        // No ads beside Haitian Creole, which AdSense doesn't support, or a translation nobody has read.
        Ads = AdPlanner.Allowed(urlLang, article.Lang) && TranslatedFrom is null ? AdPlanner.Plan(SafeBody, ads) : new AdPlan(SafeBody, null, false);
        if (Ads.Any) HttpContext.Items[SecurityHeadersMiddleware.AdPage] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
        var description = Describe(article);
        var image = MediaUrls.Resolve(storage, article.HeroImagePath);
        ShareUrl = HttpContext.Origin() + canonicalPath;
        var absoluteUrl = SiteUrls.Absolute(storage.SiteBaseUrl, canonicalPath);
        var recipe = image is null ? null : RecipeReader.Read(SafeBody);
        var meta = new PageMeta
        {
            Title = $"{article.Title} | Kreyol Music",
            Description = description,
            CanonicalPath = IsFallback ? originalPath : canonicalPath,
            OgType = "article",
            ImageUrl = image,
            ImageAlt = article.Title,
            PublishedAt = article.PublishedAt,
            Section = article.SubcategoryTitle,
            XDefaultPath = originalPath,
            JsonLd = recipe is null ? JsonLd.NewsArticle(article, absoluteUrl, image, description)
                : JsonLd.Recipe(article, recipe, Site?.Name.Trim(), absoluteUrl, image!, description),
        };
        // hreflang only for languages that really have a translation.
        foreach (var l in Languages.All.Where(article.HasLanguage))
            meta.Alternates[l] = SiteUrls.Article(l, article.NewsId, article.SlugFor(l));
        Meta = meta;
        Social = await socialLoader.LoadAsync(urlLang, TargetType.News, article.NewsId, canonicalPath, "social.comments",
            TempData[SocialBlock.FlashKey] as string, ct);
        More = await moreLikeThis.ForArticleAsync(article, urlLang, ct);
        await CountViewAsync(article.NewsId, ct);
        return Page();
    }

    /// <summary>Adds one to today's view count for the admin dashboard. A failure never breaks the page.</summary>
    private async Task CountViewAsync(long newsId, CancellationToken ct)
    {
        if (!ViewCounting.Counts(Request)) return;
        try { await views.AddAsync(newsId, DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime), ct); }
        catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning(e, "Could not count a view of article {NewsId}", newsId); }
    }

    /// <summary>The summary, or the start of the body as plain text, at most 160 characters.</summary>
    internal static string? Describe(Article a) => TextSummary.Describe(a.Summary, a.BodyHtml);
}
