using KreyolMusic.Core.Admin;
using KreyolMusic.Core.Content;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin/events: every event with its state, culture, category, dates and translations, with filters
/// and counts per state.</summary>
public sealed class EventsModel(CurrentAdmin current, IAdminStore store, AdminService admins, SiteRegistry sites, StorageOptions storage,
    TimeProvider time)
    : AdminPageModel(current)
{
    protected override string? RequiredSection => AdminSections.Events;

    [BindProperty(SupportsGet = true, Name = "state")] public string? State { get; set; }
    [BindProperty(SupportsGet = true, Name = "culture")] public int? Culture { get; set; }
    [BindProperty(SupportsGet = true, Name = "kind")] public string? Kind { get; set; }
    [BindProperty(SupportsGet = true, Name = "q")] public string? Search { get; set; }
    [BindProperty(SupportsGet = true, Name = "from")] public DateOnly? From { get; set; }
    [BindProperty(SupportsGet = true, Name = "to")] public DateOnly? To { get; set; }
    [BindProperty(SupportsGet = true, Name = "flag")] public string? Flag { get; set; }
    [BindProperty(SupportsGet = true, Name = "page")] public int PageNumber { get; set; } = 1;

    public AdminEventPage Result { get; private set; } = new([], 0, 1, 25);
    public IReadOnlyDictionary<string, long> Counts { get; private set; } = new Dictionary<string, long>();
    public IReadOnlyList<Site> Sites { get; private set; } = [];
    public bool Filtered => Flag is not null || Culture is not null || Kind is not null || !string.IsNullOrWhiteSpace(Search) || From is not null || To is not null;

    public async Task OnGetAsync(CancellationToken ct)
    {
        Title = "Events";
        if (!ArticleStates.IsValid(State)) State = null;
        if (!EventKinds.IsValid(Kind)) Kind = null;
        if (!EventFlags.IsValid(Flag)) Flag = null;
        Search = string.IsNullOrWhiteSpace(Search) ? null : Search.Trim()[..Math.Min(100, Search.Trim().Length)];
        Counts = await store.EventCountsAsync(ct);
        Sites = await sites.AllAsync(ct);
        Result = await store.EventsAsync(new AdminEventQuery(State, Culture, Kind, Search, From, To, Math.Clamp(PageNumber, 1, 10_000),
            Flag: Flag, Today: DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime)), ct);
    }

    /// <summary>Takes every past event (not historical) that still awaits review offline.</summary>
    public async Task<IActionResult> OnPostOfflineStaleAsync(CancellationToken ct)
    {
        var count = await admins.OfflineStaleEventsAsync(Admin, HttpContext.ClientIp(), ct);
        if (count is null) return Forbid();
        SetFlash(count switch { 0 => "No past events were waiting.", 1 => "1 past event taken offline.", var n => $"{n} past events taken offline." });
        return Redirect("/admin/events?state=offline");
    }

    public string Url(string? state = "", int? page = null)
    {
        var q = new List<string>();
        void Add(string k, object? v) { if (v is not null && v.ToString() is { Length: > 0 } s) q.Add($"{k}={Uri.EscapeDataString(s)}"); }
        Add("state", state == "" ? State : state);
        Add("flag", Flag); Add("culture", Culture); Add("kind", Kind); Add("q", Search);
        Add("from", From?.ToString("yyyy-MM-dd")); Add("to", To?.ToString("yyyy-MM-dd"));
        if (page is > 1) Add("page", page);
        return "/admin/events" + (q.Count > 0 ? "?" + string.Join("&", q) : "");
    }

    public string UrlWithoutFlag()
    {
        var flag = Flag;
        Flag = null;
        try { return Url(); } finally { Flag = flag; }
    }

    public long Count(string? state) => state is null ? Counts.Values.Sum() : Counts.GetValueOrDefault(state);

    public string? Thumb(AdminEvent e) => MediaUrls.ResolveFromStorage(storage, e.MediaUrl);

    public static string PublicUrl(long id, string? lang, string? title) =>
        SiteUrls.Event(lang is { } l && Languages.IsSupported(l) ? l : "en", id, Slug.From(title ?? "", "event"));

    public static string Dates(DateOnly? start, DateOnly? end) =>
        start is not { } s ? "No date" : end is { } e && e != s ? $"{s:d MMM yyyy} – {e:d MMM yyyy}" : s.ToString("d MMM yyyy");
}
