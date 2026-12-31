using System.Globalization;
using KreyolMusic.Core.Admin;
using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Links;
using KreyolMusic.Core.Market;
using KreyolMusic.Core.Playlists;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Admin;

/// <summary>/admin/qr-codes/new and /admin/qr-codes/{code}/edit (owners only): choose what a QR code opens and note its place.</summary>
public sealed class QrCodeEditModel(CurrentAdmin current, IShortLinkStore links, ShortLinkService service, ShortLinkPages pages, IAdminStore admins,
    IContestStore contests, IPlaylistStore playlists, IStoreRepository stores, TimeProvider time) : AdminPageModel(current)
{
    public const int MaxChoices = 25;

    protected override bool RequiresOwner => true;

    public sealed record Choice(long Id, string Title, string Detail);

    [BindProperty(SupportsGet = true)] public string? Code { get; set; }
    [BindProperty(SupportsGet = true)] public string? Kind { get; set; }
    [BindProperty(SupportsGet = true, Name = "q")] public string? Query { get; set; }
    [BindProperty] public long? TargetId { get; set; }
    [BindProperty] public string? Address { get; set; }
    [BindProperty] public string? PageName { get; set; }
    [BindProperty] public string? Place { get; set; }

    public ShortLink? Item { get; private set; }
    public IReadOnlyList<Choice> Choices { get; private set; } = [];
    public bool HasMore { get; private set; }
    public string? Problem { get; private set; }
    public bool HasList => Kind is LinkKind.Event or LinkKind.Contest or LinkKind.Playlist or LinkKind.Business;
    public string Action => Code is null ? "/admin/qr-codes/new" : $"/admin/qr-codes/{Code}/edit";

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct)) return NotFound();
        if (Item is { } item)
        {
            Place = item.Place;
            if (item.Target.Kind == Kind) (TargetId, Address, PageName) = (item.Target.TargetId, item.Target.Path, item.Target.Title);
        }
        await ListAsync(ct);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct)) return NotFound();
        if (await TargetAsync(ct) is not { } target)
        {
            Problem = Kind == LinkKind.Page ? "Paste the address of a public page on your site, such as https://kreyolmusic.com/en/radio, and give it a name."
                : "Choose what the code opens.";
            await ListAsync(ct);
            return Page();
        }
        var code = Code;
        if (code is null) code = await service.CreateAsync(Admin, target, Place, HttpContext.ClientIp(), ct);
        else if (!await service.ChangeAsync(Admin, code, target, Place, HttpContext.ClientIp(), ct)) return NotFound();
        if (code is null) return Redirect("/admin");
        SetFlash(Code is null ? "Your QR code is ready." : "Saved.");
        return Redirect($"/admin/qr-codes/{code}");
    }

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        if (Code is not null && (Item = await links.GetAsync(Admin.UserId, Code, time.GetUtcNow(), ct)) is null) return false;
        if (Kind is null || !LinkKind.All.Contains(Kind)) Kind = Item?.Target.Kind ?? LinkKind.Event;
        Query = string.IsNullOrWhiteSpace(Query) ? null : Query.Trim()[..Math.Min(100, Query.Trim().Length)];
        Title = Item is null ? "New QR code" : "Change QR code";
        return true;
    }

    private async Task<LinkTarget?> TargetAsync(CancellationToken ct)
    {
        if (Kind == LinkKind.App) return new LinkTarget(LinkKind.App, null, null, "Kreyol Music radio app");
        if (Kind == LinkKind.Page)
            return pages.SitePath(Address, Request.Host.Value!) is { } path && !string.IsNullOrWhiteSpace(PageName)
                ? new LinkTarget(LinkKind.Page, null, path, PageName.Trim()) : null;
        if (TargetId is not { } id) return null;
        // Kept as it was, even when it is no longer in the list (a past event, a playlist taken down).
        if (Item is { } item && item.Target.Kind == Kind && item.Target.TargetId == id) return item.Target;
        var title = Kind switch
        {
            LinkKind.Event => (await admins.EventAsync(id, null, ct))?.Title,
            LinkKind.Contest => (await contests.AdminGetAsync(Admin.UserId, id, ct))?.TitleEn,
            LinkKind.Playlist => (await playlists.GetAsync(id, null, ct))?.Title,
            _ => await stores.GetAsync(id, time.GetUtcNow(), ct) is { IsListed: true } s ? s.Name : null,
        };
        return string.IsNullOrWhiteSpace(title) ? null : new LinkTarget(Kind!, id, null, title.Trim());
    }

    private async Task ListAsync(CancellationToken ct)
    {
        IEnumerable<Choice> found = Kind switch
        {
            LinkKind.Event => await EventsAsync(ct),
            LinkKind.Contest => (await contests.AdminListAsync(Admin.UserId, ct)).Where(c => Has(c.TitleEn) || Has(c.TitleFr))
                .Select(c => new Choice(c.ContestId, c.TitleEn, ContestsModel.State(c, time.GetUtcNow()).Label + " · closes " + ContestText.Day(c.ClosesAt, "en"))),
            LinkKind.Playlist => (await playlists.ListedAsync(500, ct)).Where(p => Has(p.Title) || Has(p.OwnerName))
                .Select(p => new Choice(p.PlaylistId, p.Title, $"by {p.OwnerName} · {p.TrackCount} {(p.TrackCount == 1 ? "song" : "songs")}")),
            LinkKind.Business => (await stores.SearchAsync(new BusinessQuery(Search: Query, Limit: MaxChoices + 1), time.GetUtcNow(), ct)).Items
                .Select(s => new Choice(s.StoreId, s.Name, string.Join(", ", new[] { s.City, s.CountryCode is null ? null : Countries.Name(s.CountryCode, "en") }.OfType<string>()))),
            _ => [],
        };
        var list = found.Take(MaxChoices + 1).ToList();
        HasMore = list.Count > MaxChoices;
        Choices = list.Take(MaxChoices).ToList();
        if (HasList && Item is { } item && item.Target.Kind == Kind && Choices.All(c => c.Id != item.Target.TargetId))
            Choices = [new Choice(item.Target.TargetId!.Value, item.Target.Title, "what it opens now"), .. Choices];
    }

    /// <summary>Coming events, soonest first; with words to look for, past ones too.</summary>
    private async Task<IEnumerable<Choice>> EventsAsync(CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), ContestText.Zone).DateTime);
        var events = (await admins.EventsAsync(new AdminEventQuery(Search: Query, From: Query is null ? today : null, PageSize: 200), ct)).Items
            .Where(e => e.State != ArticleStates.Removed && !string.IsNullOrWhiteSpace(e.Title));
        if (Query is null) events = events.OrderBy(e => e.Start);
        return events.Select(e => new Choice(e.EventId, e.Title!.Trim(),
            (e.Start?.ToString("d MMM yyyy", CultureInfo.InvariantCulture) ?? "No date") + (e.State == ArticleStates.Live ? "" : " · " + ArticleStates.Label(e.State))));
    }

    private bool Has(string text) => Query is null || CultureInfo.InvariantCulture.CompareInfo.IndexOf(text, Query, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
}
