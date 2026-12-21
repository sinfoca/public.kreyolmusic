using KreyolMusic.Core.Content;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.About;

/// <summary>About Kreyol Music, /{lang}/about (the live site's /connect): mission, team, labels, the artists
/// Jeff Wainwright produced, the live-productions photo archive (a news subcategory) and contacts.</summary>
public sealed class IndexModel(IAboutRepository about, IMusicRepository music, AboutOptions options, StorageOptions storage)
    : SitePageModel
{
    public const int GalleryMax = 500;

    public AboutOptions Options => options;
    public IReadOnlyList<TeamMember> Team { get; private set; } = [];
    public IReadOnlyList<(Label Label, int From, int? To)> Labels { get; private set; } = [];
    public IReadOnlyList<(string Name, string? Url)> Produced { get; private set; } = [];
    public Gallery Archive { get; private set; } = new([], 0);

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        // Without a language the choice comes from the cookie or browser, so it can't be permanent.
        if (!Languages.IsSupported(RouteLang)) return Redirect(SiteUrls.About(Lang));

        var ids = AboutContent.ProducedArtists.Where(a => a.ArtistId is not null).Select(a => a.ArtistId!.Value).ToList();
        var teamTask = about.GetTeamAsync(Lang, ct);
        var labelsTask = music.GetLabelsAsync(ct);
        var namesTask = about.GetPublicArtistNamesAsync(ids, ct);
        var archiveTask = about.GetGalleryAsync(options.ArchiveSubcategoryId, Lang, GalleryMax, ct);
        await Task.WhenAll(teamTask, labelsTask, namesTask, archiveTask);

        Team = teamTask.Result;
        var labels = labelsTask.Result;
        Labels = AboutContent.Labels
            .Select(x => (Label: labels.FirstOrDefault(l => l.LabelId == x.LabelId), x.From, x.To))
            .Where(x => x.Label is not null)
            .Select(x => (x.Label!, x.From, x.To))
            .ToList();
        var names = namesTask.Result;
        Produced = AboutContent.ProducedArtists
            .Select(a => (a.Name, a.ArtistId is { } id && names.TryGetValue(id, out var dbName)
                ? SiteUrls.Artist(Lang, id, Core.Content.Artists.SlugFor(dbName))
                : (string?)null))
            .ToList();
        Archive = archiveTask.Result;

        var meta = new PageMeta
        {
            Title = T("about.title") + " | Kreyol Music",
            Description = T("about.lead"),
            CanonicalPath = SiteUrls.About(Lang),
            ImageUrl = MediaUrls.Resolve(storage, storage.DefaultShareImage),
        };
        AddLanguageAlternates(meta, SiteUrls.About);
        Meta = meta;
        return Page();
    }
}
