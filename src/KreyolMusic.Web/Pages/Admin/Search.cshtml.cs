using KreyolMusic.Core.Admin;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Admin;

public sealed record SearchHit(string Title, string Url, string Meta, (string Label, string Css)? State = null);

/// <summary>Total null: there are more, but not counted.</summary>
public sealed record SearchGroup(string Label, IReadOnlyList<SearchHit> Hits, long? Total, string AllUrl);

/// <summary>/admin/search?q=: articles, events, releases, artists and fans by name, only in this admin's sections.</summary>
public sealed class SearchModel(CurrentAdmin current, IAdminStore store, ICatalogAdminStore catalog, IFanAccountStore fans, TimeProvider time,
    ILogger<SearchModel> log) : AdminPageModel(current)
{
    public const int PerGroup = 6;

    [BindProperty(SupportsGet = true, Name = "q")] public string? Query { get; set; }
    public IReadOnlyList<SearchGroup> Groups { get; private set; } = [];
    public List<string> Problems { get; } = [];

    public async Task OnGetAsync(CancellationToken ct)
    {
        Title = "Search";
        Query = string.IsNullOrWhiteSpace(Query) ? null : Query.Trim()[..Math.Min(100, Query.Trim().Length)];
        if (Query is not { } q) return;
        var esc = Uri.EscapeDataString(q);
        (string, string)? State(string s) => (ArticleStates.Label(s), s);
        var groups = new List<SearchGroup>();
        async Task Add(string section, string label, Func<Task<SearchGroup>> find)
        {
            if (!Admin.Can(section)) return;
            try { if (await find() is { Hits.Count: > 0 } g) groups.Add(g); }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Admin search: {Part} failed", label); Problems.Add(label); }
        }
        await Add(AdminSections.News, "Articles", async () =>
        {
            var r = await store.ArticlesAsync(new AdminArticleQuery(Search: q, PageSize: PerGroup), ct);
            return new("Articles", r.Items.Select(a => new SearchHit(a.Title ?? "(no title)", $"/admin/articles/{a.NewsId}",
                $"{a.SiteName}{(a.AuthorName is null ? "" : " · " + a.AuthorName)}{(a.CreatedAt is { } c ? $" · {c:d MMM yyyy}" : "")}", State(a.State))).ToList(), r.Total, "/admin/articles?q=" + esc);
        });
        await Add(AdminSections.Events, "Events", async () =>
        {
            var r = await store.EventsAsync(new AdminEventQuery(Search: q, PageSize: PerGroup), ct);
            return new("Events", r.Items.Select(e => new SearchHit(e.Title ?? "(no title)", $"/admin/events/{e.EventId}",
                $"{EventKinds.Label(e.Kind)} · {e.SiteName} · {EventsModel.Dates(e.Start, e.End)}", State(e.State))).ToList(), r.Total, "/admin/events?q=" + esc);
        });
        await Add(AdminSections.Music, "Music", async () =>
        {
            var r = await catalog.ReleasesAsync(new AdminReleaseQuery(Search: q, PageSize: PerGroup), ct);
            return new("Music", r.Items.Select(x => new SearchHit(x.Title, $"/admin/music/{x.ReleaseId}",
                $"{x.LabelName ?? "No label"}{(x.Date is { } d ? $" · {d.Year}" : "")}{(x.Artists is null ? "" : " · " + x.Artists)}", State(x.State))).ToList(), r.Total, "/admin/music?q=" + esc);
        });
        await Add(AdminSections.Artists, "Artists", async () =>
        {
            var r = await catalog.ArtistsAsync(new AdminArtistQuery(Search: q, PageSize: PerGroup), ct);
            return new("Artists", r.Items.Select(x => new SearchHit(x.Name, $"/admin/artists/{x.ArtistId}", $"{x.Role ?? "No role"} · {x.SiteName}",
                (ArtistsModel.StateLabel(x.State), x.State))).ToList(), r.Total, "/admin/artists?q=" + esc);
        });
        await Add(AdminSections.Community, "Fans", async () =>
        {
            var found = await fans.ListAsync(Admin.UserId, q, null, time.GetUtcNow(), PerGroup + 1, 0, ct);
            var hits = found.Take(PerGroup).Select(f => new SearchHit(f.Name, $"/admin/fans/{f.MemberId}", $"{f.Email} · joined {f.CreatedAt:d MMM yyyy}")).ToList();
            return new("Fans", hits, found.Count > PerGroup ? null : hits.Count, "/admin/fans?q=" + esc);
        });
        Groups = groups;
    }
}
