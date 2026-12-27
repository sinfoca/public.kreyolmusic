using KreyolMusic.Core.Admin;
using KreyolMusic.Core.Content;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin/music/new and /admin/music/{id}: a release (label, type, date, description, listening link, cover,
/// status and featuring dates) with its tracks and their artist credits, edited on one page.</summary>
[RequestFormLimits(MultipartBodyLengthLimit = 6 * 1024 * 1024)]
[RequestSizeLimit(6 * 1024 * 1024)]
public sealed class ReleaseEditModel(CurrentAdmin current, ICatalogAdminStore store, CatalogAdminService catalog,
    StorageOptions storage, TimeProvider time) : AdminPageModel(current)
{
    public const int FeatureMonths = 3;
    protected override string? RequiredSection => AdminSections.Music;

    [BindProperty(SupportsGet = true, Name = "id")] public long? Id { get; set; }

    [BindProperty] public string? ReleaseTitle { get; set; }
    [BindProperty] public int? LabelId { get; set; }
    [BindProperty] public string Type { get; set; } = "album";
    [BindProperty] public DateOnly? Date { get; set; }
    [BindProperty] public string? Description { get; set; }
    [BindProperty] public string? ListenUrl { get; set; }
    [BindProperty] public DateOnly? FeaturingStart { get; set; }
    [BindProperty] public DateOnly? FeaturingEnd { get; set; }
    [BindProperty] public bool FeatureNow { get; set; }
    [BindProperty] public bool RemoveCover { get; set; }
    [BindProperty] public IFormFile? Cover { get; set; }

    public AdminReleaseDraft? Existing { get; private set; }
    public IReadOnlyList<AdminTrack> Tracks { get; private set; } = [];
    public IReadOnlyList<LabelOption> Labels { get; private set; } = [];
    public IReadOnlyList<ArtistOption> Artists { get; private set; } = [];
    public string? Error { get; private set; }
    public int? ErrorTrack { get; private set; }
    public bool IsNew => Id is null;
    public DateOnly Today => DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
    public string? CoverUrl => MediaUrls.ResolveFromStorage(storage, Existing?.CoverUrl);
    public bool FeaturedNow => Existing is { FeaturingStart: { } s, FeaturingEnd: { } e } && s <= Today && e >= Today;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (Id is { } id)
        {
            Existing = await store.ReleaseAsync(id, ct);
            if (Existing is null) return NotFound();
            var r = Existing;
            ReleaseTitle = r.Title; LabelId = r.LabelId; Type = ReleaseTypes.IsValid(r.Type) ? r.Type : "other"; Date = r.Date;
            Description = r.Description; ListenUrl = r.ListenUrl; FeaturingStart = r.FeaturingStart; FeaturingEnd = r.FeaturingEnd;
        }
        else Date = Today;
        await LoadAsync(ct);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(string? intent, CancellationToken ct)
    {
        if (Id is { } existingId)
        {
            Existing = await store.ReleaseAsync(existingId, ct);
            if (Existing is null) return NotFound();
        }
        byte[]? cover = null;
        if (Cover is { Length: > 0 })
        {
            using var ms = new MemoryStream();
            await Cover.CopyToAsync(ms, ct);
            cover = ms.ToArray();
        }
        if (FeatureNow) { FeaturingStart = Today; FeaturingEnd = Today.AddMonths(FeatureMonths); }
        var status = intent switch
        {
            "publish" => CatalogStatus.Live,
            "review" => CatalogStatus.Pending,
            "remove" => CatalogStatus.Removed,
            _ => Existing is null ? CatalogStatus.Pending : StatusOf(Existing.State),
        };
        var form = new ReleaseForm
        {
            LabelId = LabelId, Title = ReleaseTitle?.Trim(), Type = Type, Date = Date, Description = Description?.Trim(),
            ListenUrl = ListenUrl?.Trim(), Status = status, FeaturingStart = FeaturingStart, FeaturingEnd = FeaturingEnd,
            RemoveCover = RemoveCover, Cover = cover,
        };
        var (releaseId, outcome, problem) = await catalog.SaveReleaseAsync(Admin, Id, form, HttpContext.ClientIp(), ct);
        if (outcome == AdminOutcome.NotFound) return NotFound();
        if (outcome == AdminOutcome.Ok)
        {
            SetFlash(intent switch
            {
                "publish" => "Published.",
                "review" => "Saved as pending. It stays off the site until it's published.",
                "remove" => "Removed from the site.",
                _ => Existing is null ? "Release created. Add its tracks below." : "Saved.",
            });
            return Redirect($"/admin/music/{releaseId}" + (Existing is null ? "#tracks" : ""));
        }
        Error = problem ?? "Not saved.";
        await LoadAsync(ct);
        return Page();
    }

    /// <summary>Adds a track (no TrackId) or saves one.</summary>
    public async Task<IActionResult> OnPostTrackAsync(int? trackId, string? trackTitle, string? duration, string? url, string? status,
        CancellationToken ct)
    {
        if (Id is not { } id || await store.ReleaseAsync(id, ct) is not { } release) return NotFound();
        var form = new TrackForm { Title = trackTitle, Duration = duration, Url = url, Status = status ?? CatalogStatus.Live };
        var (savedId, outcome, problem) = await catalog.SaveTrackAsync(Admin, id, trackId, form, HttpContext.ClientIp(), ct);
        if (outcome == AdminOutcome.NotFound) return NotFound();
        if (outcome == AdminOutcome.Ok)
        {
            SetFlash(trackId is null ? "Track added. Credit its artists below it." : status == CatalogStatus.Removed ? "Track removed." : "Track saved.");
            return Redirect($"/admin/music/{id}#track-{savedId}");
        }
        return await ShowAsync(release, problem ?? "Track not saved.", trackId ?? 0, ct);
    }

    /// <summary>Credits an artist on a track (by name from the list), marks a credit featured or main, or removes it.</summary>
    public async Task<IActionResult> OnPostCreditAsync(int trackId, int? artistId, string? artistName, string? credit, CancellationToken ct)
    {
        if (Id is not { } id || await store.ReleaseAsync(id, ct) is not { } release) return NotFound();
        var tracks = await store.TracksAsync(id, ct);
        if (tracks.All(t => t.TrackId != trackId)) return NotFound();
        if (artistId is null && !string.IsNullOrWhiteSpace(artistName))
        {
            var options = await store.ArtistOptionsAsync(ct);
            artistId = options.FirstOrDefault(a => string.Equals(a.Name.Trim(), artistName.Trim(), StringComparison.OrdinalIgnoreCase))?.ArtistId;
            if (artistId is null)
                return await ShowAsync(release, $"No artist is called “{artistName.Trim()}”. Pick a name from the list, or create the artist first.", trackId, ct);
        }
        if (artistId is not { } artist) return await ShowAsync(release, "Choose an artist.", trackId, ct);
        var outcome = await catalog.CreditAsync(Admin, id, trackId, artist, credit ?? "add", HttpContext.ClientIp(), ct);
        if (outcome == AdminOutcome.NotFound) return NotFound();
        if (outcome != AdminOutcome.Ok) return BadRequest();
        SetFlash(credit switch { "remove" => "Credit removed.", "featured" => "Marked as featured.", "main" => "Marked as main artist.", _ => "Artist credited." });
        return Redirect($"/admin/music/{id}#track-{trackId}");
    }

    private async Task<IActionResult> ShowAsync(AdminReleaseDraft release, string error, int track, CancellationToken ct)
    {
        Existing = release;
        ReleaseTitle = release.Title; LabelId = release.LabelId; Type = release.Type; Date = release.Date;
        Description = release.Description; ListenUrl = release.ListenUrl; FeaturingStart = release.FeaturingStart; FeaturingEnd = release.FeaturingEnd;
        Error = error;
        ErrorTrack = track;
        await LoadAsync(ct);
        return Page();
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        Title = IsNew ? "New release" : "Edit release";
        Labels = await store.LabelsAsync(ct);
        if (Id is { } id)
        {
            Tracks = await store.TracksAsync(id, ct);
            Artists = await store.ArtistOptionsAsync(ct);
        }
    }

    private static string StatusOf(string state) => state switch
    {
        ArticleStates.Live => CatalogStatus.Live, ArticleStates.Removed => CatalogStatus.Removed, _ => CatalogStatus.Pending,
    };

    public static string TrackStatus(string state) => StatusOf(state);

    public string PublicUrl => Existing is null ? "#" : SiteUrls.Release("en", Existing.ReleaseId, Slug.From(Existing.Title, "release"));
}
