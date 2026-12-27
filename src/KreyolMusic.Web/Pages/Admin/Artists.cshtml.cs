using KreyolMusic.Core.Admin;
using KreyolMusic.Core.Content;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin/artists: every artist with photo, role, culture, status, credits and links, with filters and counts.</summary>
public sealed class ArtistsModel(CurrentAdmin current, ICatalogAdminStore store, SiteRegistry sites, StorageOptions storage)
    : AdminPageModel(current)
{
    protected override string? RequiredSection => AdminSections.Artists;

    [BindProperty(SupportsGet = true, Name = "state")] public string? State { get; set; }
    [BindProperty(SupportsGet = true, Name = "culture")] public int? Culture { get; set; }
    [BindProperty(SupportsGet = true, Name = "role")] public long? Role { get; set; }
    [BindProperty(SupportsGet = true, Name = "q")] public string? Search { get; set; }
    [BindProperty(SupportsGet = true, Name = "flag")] public string? Flag { get; set; }
    [BindProperty(SupportsGet = true, Name = "page")] public int PageNumber { get; set; } = 1;

    public AdminPage<AdminArtist> Result { get; private set; } = new([], 0, 1, 30);
    public IReadOnlyDictionary<string, long> Counts { get; private set; } = new Dictionary<string, long>();
    public IReadOnlyList<Site> Sites { get; private set; } = [];
    public IReadOnlyList<AdminArtistRole> Roles { get; private set; } = [];
    public bool Filtered => Culture is not null || Role is not null || !string.IsNullOrWhiteSpace(Search) || Flag is not null;

    public async Task OnGetAsync(CancellationToken ct)
    {
        Title = "Artists";
        if (!ArticleStates.IsValid(State)) State = null;
        if (Flag is not null && !CatalogFlags.Artist.Contains(Flag)) Flag = null;
        Search = string.IsNullOrWhiteSpace(Search) ? null : Search.Trim()[..Math.Min(100, Search.Trim().Length)];
        Counts = await store.ArtistCountsAsync(ct);
        Sites = await sites.AllAsync(ct);
        Roles = await store.ArtistRolesAsync(ct);
        Result = await store.ArtistsAsync(new AdminArtistQuery(State, Culture, Role, Search, Flag, Math.Clamp(PageNumber, 1, 10_000)), ct);
    }

    public string Url(string? state = "", int? page = null, bool keepFlag = true)
    {
        var q = new List<string>();
        void Add(string k, object? v) { if (v is not null && v.ToString() is { Length: > 0 } s) q.Add($"{k}={Uri.EscapeDataString(s)}"); }
        Add("state", state == "" ? State : state);
        if (keepFlag) Add("flag", Flag);
        Add("culture", Culture); Add("role", Role); Add("q", Search);
        if (page is > 1) Add("page", page);
        return "/admin/artists" + (q.Count > 0 ? "?" + string.Join("&", q) : "");
    }

    public long Count(string? state) => state is null ? Counts.Values.Sum() : Counts.GetValueOrDefault(state);

    public string? Photo(string? url) => MediaUrls.ResolveFromStorage(storage, url);

    public static string StateLabel(string state) => state == ArticleStates.Offline ? "Inactive" : ArticleStates.Label(state);
}
