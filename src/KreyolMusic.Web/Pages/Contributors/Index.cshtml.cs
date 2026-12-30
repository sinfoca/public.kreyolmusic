using KreyolMusic.Core.Content;
using KreyolMusic.Core.Routing;
using KreyolMusic.Core.Translation;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Contributors;

/// <summary>Contributors: /{lang}/contributors, filtered with ?type=journalist|dj|podcaster|musician
/// (the live site's filter). The live site's /contributors redirects here.</summary>
public sealed class IndexModel(IContributorRepository contributors, ITranslationStore translations) : SitePageModel
{
    [BindProperty(SupportsGet = true, Name = "type")] public string? Type { get; set; }

    public IReadOnlyList<Contributor> Items { get; private set; } = [];

    /// <summary>Type key → number of contributors of that type; only types someone has.</summary>
    public IReadOnlyList<(string Key, int Count)> Types { get; private set; } = [];

    public int AllCount { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var type = string.IsNullOrWhiteSpace(Type) ? null : Type.Trim().ToLowerInvariant();
        if (type is not null && !Core.Content.Contributors.TypeKeys.Contains(type)) type = null;

        // Without a language the choice comes from the cookie or browser, so it can't be permanent.
        if (!Languages.IsSupported(RouteLang)) return Redirect(SiteUrls.Contributors(Lang, type));
        // An unknown or differently written type goes to the canonical list.
        if (Type is not null && Type != type) return RedirectPermanent(SiteUrls.Contributors(Lang, type));

        var all = await contributors.GetContributorsAsync(ct);
        AllCount = all.Count;
        Types = Core.Content.Contributors.TypeKeys
            .Select(k => (k, all.Count(c => c.Types.Contains(k))))
            .Where(t => t.Item2 > 0)
            .ToList();
        Type = type;
        Items = await translations.InLanguageAsync(type is null ? all : all.Where(c => c.Types.Contains(type)).ToList(), Lang, ct);

        var meta = new PageMeta
        {
            Title = (type is null ? T("contributors.heading") : $"{T("contributors.type." + type)} · {T("contributors.title")}")
                    + " | Kreyol Music",
            Description = T("contributors.lead"),
            CanonicalPath = SiteUrls.Contributors(Lang, type),
        };
        AddLanguageAlternates(meta, l => SiteUrls.Contributors(l, type));
        Meta = meta;
        return Page();
    }
}
