using Ganss.Xss;
using KreyolMusic.Core.Content;
using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Routing;
using KreyolMusic.Core.Social;
using KreyolMusic.Core.Translation;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Events;

/// <summary>/{lang}/events/{id}/{slug}. Like articles: a wrong or missing slug, or the legacy
/// /events/{id}, gets a 301 to the canonical address.</summary>
public sealed class EventModel(
    IEventRepository events,
    SiteRegistry sites,
    HtmlSanitizer sanitizer,
    StorageOptions storage,
    SocialBlockLoader socialLoader,
    IEventGoingStore goingStore,
    ITranslationStore translations,
    MoreLikeThis moreLikeThis,
    TimeProvider time) : SitePageModel
{
    [BindProperty(SupportsGet = true)] public long Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? Slug { get; set; }

    public Event Event { get; private set; } = null!;
    public Site? Site { get; private set; }
    public string? SafeSummary { get; private set; }
    public string SafeBody { get; private set; } = "";
    public bool IsFallback { get; private set; }
    /// <summary>The original's address, when the text shown is an automatic translation.</summary>
    public string? TranslatedFrom { get; private set; }
    /// <summary>Null when the event is over or historical, and nobody can go any more.</summary>
    public GoingState? Going { get; private set; }
    public string? GoingFlash { get; private set; }
    public string ShareUrl { get; private set; } = "";
    public SocialBlock Social { get; private set; } = null!;
    public IReadOnlyList<MorePick> More { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var urlLang = Languages.IsSupported(RouteLang) ? RouteLang! : Languages.Default;
        RouteLang = urlLang;

        var ev = await events.GetEventAsync(Id, urlLang, ct);
        if (ev is null) return NotFound();

        var canonicalPath = SiteUrls.Event(urlLang, ev.EventId, ev.SlugFor(urlLang));
        if (!string.Equals(Request.Path.Value, canonicalPath, StringComparison.Ordinal))
            return RedirectPermanent(canonicalPath + Request.QueryString);

        Event = ev;
        IsFallback = !ev.HasLanguage(urlLang);
        Site = ev.SiteId > 0 ? await sites.FindAsync(ev.SiteId, ct) : null;
        var summary = Plain(ev.SummaryHtml);
        var bodyText = Plain(ev.BodyHtml);
        SafeBody = bodyText.Length > 0 ? sanitizer.Sanitize(ev.BodyHtml!) : TextSummary.SafeHtml(sanitizer, ev.SummaryHtml) ?? "";
        // Show the short description above the body only when the body doesn't already say it.
        if (bodyText.Length > 0 && summary.Length > 0 && !bodyText.Contains(summary[..Math.Min(40, summary.Length)]))
            SafeSummary = TextSummary.SafeHtml(sanitizer, ev.SummaryHtml);

        var originalPath = SiteUrls.Event(ev.OriginalLang, ev.EventId, ev.SlugFor(ev.OriginalLang));
        if (ev.Lang != ev.OriginalLang && await translations.IsAutomaticAsync(TranslationKind.Event, ev.EventId, ev.Lang, ct))
            TranslatedFrom = originalPath;
        ShareUrl = HttpContext.Origin() + canonicalPath;
        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        if (!ev.IsHistorical && ev.LastDay >= today)
            Going = await goingStore.GetStateAsync(User.MemberId(), ev.EventId, ct);
        GoingFlash = TempData[GoingModel.FlashKey] as string;
        var meta = new PageMeta
        {
            Title = $"{ev.Title} | Kreyol Music",
            Description = TextSummary.Describe(ev.SummaryHtml, ev.BodyHtml),
            CanonicalPath = IsFallback ? originalPath : canonicalPath,
            ShareUrl = ShareUrl,
            OgType = "article",
            ImageUrl = MediaUrls.Resolve(storage, ev.ImagePath),
            ImageAlt = ev.Title,
            XDefaultPath = originalPath,
        };
        meta.JsonLd = JsonLd.Event(ev, SiteUrls.Absolute(storage.SiteBaseUrl, meta.CanonicalPath), meta.ImageUrl, meta.Description);
        foreach (var l in Languages.All.Where(ev.HasLanguage))
            meta.Alternates[l] = SiteUrls.Event(l, ev.EventId, ev.SlugFor(l));
        Meta = meta;

        Social = await socialLoader.LoadAsync(urlLang, TargetType.Event, ev.EventId, canonicalPath, "social.comments",
            TempData[SocialBlock.FlashKey] as string, ct);
        More = await moreLikeThis.ForEventAsync(ev, urlLang, today, ct);
        return Page();
    }

    private static string Plain(string? html) =>
        string.Join(' ', TextSummary.StripTags(html).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
