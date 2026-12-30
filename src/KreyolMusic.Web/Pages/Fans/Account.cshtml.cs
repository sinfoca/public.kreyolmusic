using KreyolMusic.Core.Content;
using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Market;
using KreyolMusic.Core.Playlists;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Fans;

/// <summary>The fan's portal home: what is new from who they follow, their artists, cultures, events and playlists, and a way
/// to every page of their account. A part that is still empty offers something to start with.</summary>
[Authorize]
public sealed class AccountModel(IFanStore store, SiteRegistry sites, FanCookies cookies,
    KreyolMusic.Core.Follow.IFollowRepository follows, IEventGoingStore going,
    KreyolMusic.Core.Alerts.IAlertStore alerts, IContestStore contests,
    IPlaylistStore playlists, IMemberEventStore memberEvents, IStoreRepository stores, IEventRepository events,
    SongCatalog catalog, TimeProvider time) : SitePageModel
{
    public const int FeedCount = 6;
    public const int ArtistCount = 12;
    public const int PlaylistCount = 4;
    /// <summary>Someone who follows fewer artists or cultures than this gets ideas for more.</summary>
    public const int FewFollows = 4;
    private const int ArtistIdeaCount = 6;
    private const int CultureIdeaCount = 4;
    private const int EventIdeaCount = 3;

    public IReadOnlyList<KreyolMusic.Core.Follow.FollowedArtist> Following { get; private set; } = [];
    public IReadOnlyList<KreyolMusic.Core.Follow.FollowedCulture> Cultures { get; private set; } = [];
    /// <summary>What became public in the last 30 days from the artists and cultures the fan follows.</summary>
    public IReadOnlyList<KreyolMusic.Core.Alerts.NewItem> New { get; private set; } = [];
    /// <summary>Upcoming events the fan said they are going to.</summary>
    public IReadOnlyList<GoingEvent> Going { get; private set; } = [];
    /// <summary>Contest prizes the fan was told about.</summary>
    public IReadOnlyList<WonPrize> Prizes { get; private set; } = [];
    /// <summary>What became public on the whole site, for when nothing is new from who the fan follows.</summary>
    public IReadOnlyList<KreyolMusic.Core.Alerts.NewItem> NewOnSite { get; private set; } = [];
    public IReadOnlyList<Playlist> Playlists { get; private set; } = [];
    public IReadOnlyList<ArtistSummary> ArtistIdeas { get; private set; } = [];
    public IReadOnlyList<Site> CultureIdeas { get; private set; } = [];
    public IReadOnlyList<EventSummary> EventIdeas { get; private set; } = [];
    /// <summary>The open contest that closes first, if the fan may enter it.</summary>
    public Contest? OpenContest { get; private set; }
    public bool ContestEntered { get; private set; }
    public IReadOnlyDictionary<string, int> Counts { get; private set; } = new Dictionary<string, int>();
    public IReadOnlyList<Site> Sites { get; private set; } = [];
    public Member Member { get; private set; } = null!;
    public Site? Site { get; private set; }
    public MemberLocation Location { get; private set; } = MemberLocation.None;
    public IReadOnlyList<string> Genres { get; private set; } = [];
    public MemberCompany Company { get; private set; } = MemberCompany.Personal;
    public DateTimeOffset Now { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var member = User.MemberId() is { } id ? await store.GetMemberByIdAsync(id, ct) : null;
        if (member is null)
        {
            cookies.Clear(HttpContext);
            return Redirect(SiteUrls.SignIn(Lang));
        }
        if (member.Status == MemberStatus.Pending) return Redirect(SiteUrls.Join(Lang));

        var me = member.MemberId;
        Now = time.GetUtcNow();
        var today = DateOnly.FromDateTime(Now.UtcDateTime);
        Member = member;
        Sites = await sites.AllAsync(ct);
        Site = Sites.FirstOrDefault(s => s.SiteId == member.SiteId);
        Following = await follows.MineAsync(me, ct);
        Cultures = await follows.MyCulturesAsync(me, ct);
        if (Following.Count + Cultures.Count > 0)
            New = InTurn(await alerts.ListNewAsync(me, Lang, Now.AddDays(-30), Now, 8, false, ct));
        if (New.Count == 0)
            NewOnSite = InTurn(await alerts.ListNewAsync(null, Lang, Now.AddDays(-30), Now, FeedCount, false, ct)).Take(FeedCount).ToList();
        Going = (await going.MineAsync(me, Lang, ct)).Where(e => e.IsLive && e.LastDay >= today).ToList();
        Prizes = await contests.PrizesAsync(me, null, ct);
        Location = await store.GetLocationAsync(me, ct);
        Genres = await store.GetGenresAsync(me, ct);
        Company = await store.GetCompanyAsync(me, ct);
        Playlists = await playlists.MineAsync(me, ct: ct);
        Counts = new Dictionary<string, int>
        {
            [AccountMenu.Playlists] = Playlists.Count,
            [AccountMenu.Events] = (await memberEvents.ListAsync(me, ct)).Count,
            [AccountMenu.Businesses] = (await stores.MineAsync(me, Now, ct)).Count,
        };
        await FindContestAsync(ct);
        await FindIdeasAsync(today, ct);
        Meta = new PageMeta { Title = T("account.title") + " | Kreyol Music", CanonicalPath = SiteUrls.Account(Lang), NoIndex = true };
        return Page();
    }

    /// <summary>A song, an event and a story in turn, so many new songs at once don't hide the rest.</summary>
    private static List<KreyolMusic.Core.Alerts.NewItem> InTurn(IEnumerable<KreyolMusic.Core.Alerts.NewItem> items) =>
        items.GroupBy(i => i.Kind).SelectMany(g => g.Select((item, n) => (Item: item, n))).OrderBy(x => x.n).Select(x => x.Item).ToList();

    private async Task FindContestAsync(CancellationToken ct)
    {
        // The team can't enter, nor can fans of a country the contest is not open to.
        if (Member.CanModerate) return;
        OpenContest = (await contests.ListAsync(Now, ct))
            .Where(c => c.Phase(Now) == ContestPhase.Open && (Location.CountryCode is not { } country || c.Countries.Contains(country)))
            .MinBy(c => c.ClosesAt);
        if (OpenContest is not null) ContestEntered = await contests.MineAsync(Member.MemberId, OpenContest.ContestId, ct) is not null;
    }

    private async Task FindIdeasAsync(DateOnly today, CancellationToken ct)
    {
        if (Following.Count < FewFollows)
        {
            // Another mix every day: those with a photo first, and among them those of the fan's own culture.
            var followed = Following.Select(f => f.ArtistId).ToHashSet();
            ArtistIdeas = (await catalog.GetAsync(ct)).MixArtists(today.DayNumber, int.MaxValue).Select(a => a.Artist)
                .Where(a => !followed.Contains(a.ArtistId))
                .OrderBy(a => a.ImagePath is null).ThenBy(a => a.SiteId != Member.SiteId).Take(ArtistIdeaCount).ToList();
        }
        if (Cultures.Count < FewFollows)
        {
            var followed = Cultures.Select(c => c.SiteId).ToHashSet();
            CultureIdeas = Sites.Where(s => s.SiteId != SiteUrls.GlobalSiteId && !followed.Contains(s.SiteId))
                .OrderBy(s => s.SiteId != Member.SiteId).Take(CultureIdeaCount).ToList();
        }
        if (Going.Count == 0)
            EventIdeas = EventCalendar.Group(await events.GetEventsAsync(SiteUrls.GlobalSiteId, Lang, ct: ct), today)
                .Upcoming.Take(EventIdeaCount).ToList();
    }
}
