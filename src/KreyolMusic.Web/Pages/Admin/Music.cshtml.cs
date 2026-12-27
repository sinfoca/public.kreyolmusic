using KreyolMusic.Core.Admin;
using KreyolMusic.Core.Content;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin/music: every release with cover, label, date, status, featuring, tracks and credits, with filters.</summary>
public sealed class MusicModel(CurrentAdmin current, ICatalogAdminStore store, StorageOptions storage, TimeProvider time)
    : AdminPageModel(current)
{
    protected override string? RequiredSection => AdminSections.Music;

    [BindProperty(SupportsGet = true, Name = "state")] public string? State { get; set; }
    [BindProperty(SupportsGet = true, Name = "label")] public int? Label { get; set; }
    [BindProperty(SupportsGet = true, Name = "q")] public string? Search { get; set; }
    [BindProperty(SupportsGet = true, Name = "flag")] public string? Flag { get; set; }
    [BindProperty(SupportsGet = true, Name = "page")] public int PageNumber { get; set; } = 1;

    public AdminPage<AdminRelease> Result { get; private set; } = new([], 0, 1, 25);
    public IReadOnlyDictionary<string, long> Counts { get; private set; } = new Dictionary<string, long>();
    public IReadOnlyList<LabelOption> Labels { get; private set; } = [];
    public bool Filtered => Label is not null || !string.IsNullOrWhiteSpace(Search) || Flag is not null;
    public static readonly IReadOnlyList<string> States = [ArticleStates.Live, ArticleStates.Pending, ArticleStates.Removed];

    public async Task OnGetAsync(CancellationToken ct)
    {
        Title = "Music";
        if (!States.Contains(State ?? "")) State = null;
        if (Flag is not null && !CatalogFlags.Release.Contains(Flag)) Flag = null;
        Search = string.IsNullOrWhiteSpace(Search) ? null : Search.Trim()[..Math.Min(100, Search.Trim().Length)];
        Counts = await store.ReleaseCountsAsync(ct);
        Labels = await store.LabelsAsync(ct);
        Result = await store.ReleasesAsync(new AdminReleaseQuery(State, Label, Search, Flag,
            DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime), Math.Clamp(PageNumber, 1, 10_000)), ct);
    }

    public string Url(string? state = "", int? page = null, bool keepFlag = true)
    {
        var q = new List<string>();
        void Add(string k, object? v) { if (v is not null && v.ToString() is { Length: > 0 } s) q.Add($"{k}={Uri.EscapeDataString(s)}"); }
        Add("state", state == "" ? State : state);
        if (keepFlag) Add("flag", Flag);
        Add("label", Label); Add("q", Search);
        if (page is > 1) Add("page", page);
        return "/admin/music" + (q.Count > 0 ? "?" + string.Join("&", q) : "");
    }

    public long Count(string? state) => state is null ? Counts.Values.Sum() : Counts.GetValueOrDefault(state);

    public string? Cover(string? url) => MediaUrls.ResolveFromStorage(storage, url);
}
