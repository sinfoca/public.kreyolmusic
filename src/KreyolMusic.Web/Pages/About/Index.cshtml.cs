using KreyolMusic.Core.Content;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.About;

/// <summary>One year of the timeline: labels founded and awards, then the live productions of that year.</summary>
public sealed record TimelineYear(int Year, IReadOnlyList<string> Milestones, IReadOnlyList<PastShow> Shows)
{
    /// <summary>The year's artists, each once, for the closed row.</summary>
    public string Artists => string.Join(", ", Shows
        .SelectMany(s => s.Artists.Split(", ", StringSplitOptions.RemoveEmptyEntries)).Distinct());
}

/// <summary>About Kreyol Music, /{lang}/about (the live site's /connect): mission, founder, labels, a timeline of
/// live productions, the artists Jeff Wainwright produced, the photo archive (a news subcategory), team and contacts.</summary>
public sealed class IndexModel(IAboutRepository about, IMusicRepository music, AboutOptions options, StorageOptions storage)
    : SitePageModel
{
    public const int GalleryMax = 500;

    public AboutOptions Options => options;
    public IReadOnlyList<TeamMember> Team { get; private set; } = [];
    public TeamMember? Founder { get; private set; }
    public IReadOnlyList<TimelineYear> Timeline { get; private set; } = [];
    public GalleryPhoto? HeroPhoto { get; private set; }
    public GalleryPhoto? MissionPhoto { get; private set; }
    public IReadOnlyList<GalleryPhoto> Featured { get; private set; } = [];
    public IReadOnlyList<GalleryPhoto> MorePhotos { get; private set; } = [];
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

        Founder = teamTask.Result.FirstOrDefault(m => m.ArtistId == options.FounderArtistId);
        Team = teamTask.Result.Where(m => m.ArtistId != options.FounderArtistId).ToList();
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
        var photos = Archive.Photos;
        HeroPhoto = photos.FirstOrDefault(p => p.NewsId == options.HeroPhotoId);
        MissionPhoto = photos.FirstOrDefault(p => p.NewsId == options.MissionPhotoId);
        Featured = options.FeaturedPhotoIds.Select(id => photos.FirstOrDefault(p => p.NewsId == id)).OfType<GalleryPhoto>().ToList();
        if (Featured.Count == 0) Featured = photos.Take(options.FeaturedPhotoIds.Length).ToList();
        MorePhotos = photos.Except(Featured).ToList();
        Timeline = BuildTimeline();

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

    private List<TimelineYear> BuildTimeline()
    {
        var milestones = Labels.Select(l => (Year: l.From, Text: T("about.mLabel", l.Label.Name)))
            .Concat(AboutContent.Awards.Select(a => (a.Year, Text: T(a.LabelKey)))).ToLookup(m => m.Year, m => m.Text);
        var shows = AboutShows.All.ToLookup(s => s.Year);
        return milestones.Select(m => m.Key).Union(shows.Select(s => s.Key)).Order()
            .Select(y => new TimelineYear(y, milestones[y].ToList(), shows[y].ToList())).ToList();
    }

    /// <summary>"24 December" or "December" in the page language; empty when only the year is known.</summary>
    public string When(PastShow s) => s.Month is { } m ? EventDates.MonthAndDay(m, s.Day, Lang) : "";
}
