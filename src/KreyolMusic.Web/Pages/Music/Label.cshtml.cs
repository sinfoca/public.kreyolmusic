using KreyolMusic.Core.Content;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Music;

/// <summary>/{lang}/music/labels/{id}/{slug}: the label and all its releases.</summary>
public sealed class LabelModel(IMusicRepository music, SongCatalog catalog, StorageOptions storage) : SitePageModel
{
    [BindProperty(SupportsGet = true)] public int Id { get; set; }

    public Label Label { get; private set; } = null!;
    public IReadOnlyList<ReleaseSummary> Releases { get; private set; } = [];
    public MusicSearch Search { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var label = (await music.GetLabelsAsync(ct)).FirstOrDefault(l => l.LabelId == Id);
        if (label is null) return NotFound();
        var canonical = SiteUrls.Label(Lang, label.LabelId, label.Slug);
        if (!string.Equals(Request.Path.Value, canonical, StringComparison.Ordinal))
            return RedirectPermanent(canonical + Request.QueryString);

        Label = label;
        Search = await MusicSearch.RunAsync(music, catalog, this, canonical, T("music.searchLabel", label.Name), Request.Query["q"],
            label.LabelId, ct);
        if (!Search.Active) Releases = await music.GetReleasesAsync(label.LabelId, ct: ct);
        var meta = new PageMeta
        {
            Title = $"{label.Name} | Kreyol Music",
            Description = TextSummary.Describe(label.Description, null) ?? T("music.lead"),
            CanonicalPath = canonical,
            NoIndex = Search.Active,
            ImageUrl = MediaUrls.Resolve(storage, label.LogoPath),
            ImageAlt = label.Name,
        };
        AddLanguageAlternates(meta, l => SiteUrls.Label(l, label.LabelId, label.Slug));
        Meta = meta;
        return Page();
    }
}
