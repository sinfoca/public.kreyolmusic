using KreyolMusic.Core.Admin;
using KreyolMusic.Core.Content;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin/artists/new and /admin/artists/{id}: an artist's profile, role, status, links, photo and biography
/// (one language at a time; ?lang= edits another language). Lists the releases they are credited on.</summary>
[RequestFormLimits(MultipartBodyLengthLimit = 6 * 1024 * 1024)]
[RequestSizeLimit(6 * 1024 * 1024)]
public sealed class ArtistEditModel(CurrentAdmin current, ICatalogAdminStore store, CatalogAdminService catalog, SiteRegistry sites,
    ArticleHtml html, StorageOptions storage) : AdminPageModel(current)
{
    protected override string? RequiredSection => AdminSections.Artists;

    [BindProperty(SupportsGet = true, Name = "id")] public int? Id { get; set; }
    [BindProperty(SupportsGet = true, Name = "lang")] public string? EditLang { get; set; }

    [BindProperty] public string? Name { get; set; }
    [BindProperty] public int SiteId { get; set; } = 1;
    [BindProperty] public long? RoleId { get; set; }
    [BindProperty] public string Status { get; set; } = CatalogStatus.Live;
    [BindProperty] public string? Position { get; set; }
    [BindProperty] public bool IsSolo { get; set; } = true;
    [BindProperty] public bool Collaborating { get; set; }
    [BindProperty] public string Language { get; set; } = "en";
    [BindProperty] public string? Bio { get; set; }
    [BindProperty] public bool RefreshTranslations { get; set; }
    [BindProperty] public string? ActionUrl { get; set; }
    [BindProperty] public string? SpotifyUrl { get; set; }
    [BindProperty] public string? YoutubeUrl { get; set; }
    [BindProperty] public string? ApplePodcastUrl { get; set; }
    [BindProperty] public string? InstagramUrl { get; set; }
    [BindProperty] public string? FacebookUrl { get; set; }
    [BindProperty] public string? TiktokUrl { get; set; }
    [BindProperty] public string? XUrl { get; set; }
    [BindProperty] public string? WebsiteUrl { get; set; }
    [BindProperty] public bool RemoveImage { get; set; }
    [BindProperty] public IFormFile? Image { get; set; }

    public AdminArtistDraft? Existing { get; private set; }
    public IReadOnlyList<Site> Sites { get; private set; } = [];
    public IReadOnlyList<AdminArtistRole> Roles { get; private set; } = [];
    public IReadOnlyList<AdminRelease> Releases { get; private set; } = [];
    public string? Error { get; private set; }
    public bool IsNew => Id is null;
    public string? ImageUrl => MediaUrls.ResolveFromStorage(storage, Existing?.ImageUrl);
    public bool EditingOriginal => Existing is null || Existing.OriginalLang is null || Existing.OriginalLang == Language;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (Id is { } id)
        {
            Existing = await store.ArtistAsync(id, Languages.IsSupported(EditLang) ? EditLang : null, ct);
            if (Existing is null) return NotFound();
            var a = Existing;
            Language = Languages.IsSupported(EditLang) ? EditLang! : a.Lang ?? a.OriginalLang ?? "en";
            Bio = html.Clean(a.Lang == Language ? a.Bio : a.Langs.Count == 0 ? a.LegacyBio : null) ?? "";
            Name = a.Name; SiteId = a.SiteId; RoleId = a.RoleId; Status = CatalogStatus.IsValidArtist(a.Status) ? a.Status : CatalogStatus.Inactive;
            Position = a.Position; IsSolo = a.IsSolo; Collaborating = a.Collaborating; ActionUrl = a.ActionUrl;
            SpotifyUrl = a.SpotifyUrl; YoutubeUrl = a.YoutubeUrl; ApplePodcastUrl = a.ApplePodcastUrl; InstagramUrl = a.InstagramUrl;
            FacebookUrl = a.FacebookUrl; TiktokUrl = a.TiktokUrl; XUrl = a.XUrl; WebsiteUrl = a.WebsiteUrl;
            Releases = (await store.ReleasesAsync(new AdminReleaseQuery(Search: a.Name, PageSize: 12), ct)).Items;
        }
        await LoadAsync(ct);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (Id is { } existingId)
        {
            Existing = await store.ArtistAsync(existingId, null, ct);
            if (Existing is null) return NotFound();
        }
        if (!Languages.IsSupported(Language)) Language = "en";
        byte[]? image = null;
        if (Image is { Length: > 0 })
        {
            using var ms = new MemoryStream();
            await Image.CopyToAsync(ms, ct);
            image = ms.ToArray();
        }
        var form = new ArtistForm
        {
            SiteId = SiteId, Name = Name?.Trim(), RoleId = RoleId, Status = Status, Position = Position?.Trim(), IsSolo = IsSolo,
            Collaborating = Collaborating, Lang = Language, Bio = Bio, RefreshTranslations = RefreshTranslations && EditingOriginal,
            ActionUrl = ActionUrl?.Trim(), SpotifyUrl = SpotifyUrl?.Trim(), YoutubeUrl = YoutubeUrl?.Trim(),
            ApplePodcastUrl = ApplePodcastUrl?.Trim(), InstagramUrl = InstagramUrl?.Trim(), FacebookUrl = FacebookUrl?.Trim(),
            TiktokUrl = TiktokUrl?.Trim(), XUrl = XUrl?.Trim(), WebsiteUrl = WebsiteUrl?.Trim(), RemoveImage = RemoveImage, Image = image,
        };
        var (artistId, outcome, problem) = await catalog.SaveArtistAsync(Admin, Id, form, HttpContext.ClientIp(), ct);
        if (outcome == AdminOutcome.NotFound) return NotFound();
        if (outcome == AdminOutcome.Ok)
        {
            SetFlash(Status == CatalogStatus.Live && Existing?.Status != CatalogStatus.Live ? "Saved. The profile is live." : "Saved.");
            return Redirect($"/admin/artists/{artistId}" + (Existing?.OriginalLang is { } o && o != Language ? $"?lang={Language}" : ""));
        }
        Error = problem ?? "Not saved.";
        Bio = html.Clean(Bio) ?? Bio;
        await LoadAsync(ct);
        return Page();
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        Title = IsNew ? "New artist" : "Edit artist";
        Sites = await sites.AllAsync(ct);
        Roles = await store.ArtistRolesAsync(ct);
    }

    public string PublicUrl => Existing is null ? "#" : SiteUrls.Artist("en", Existing.ArtistId, Slug.From(Existing.Name, "artist"));
}
