using KreyolMusic.Core.Content;
using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Fans;

/// <summary>The fan's portal home. More sections (followed artists, saved stories) come later.</summary>
[Authorize]
public sealed class AccountModel(IFanStore store, SiteRegistry sites, FanCookies cookies,
    KreyolMusic.Core.Follow.IFollowRepository follows, IEventGoingStore going,
    KreyolMusic.Core.Alerts.IAlertStore alerts, TimeProvider time, KreyolMusic.Core.Credits.ICreditStore credits) : SitePageModel
{
    public IReadOnlyList<KreyolMusic.Core.Follow.FollowedArtist> Following { get; private set; } = [];
    public IReadOnlyList<KreyolMusic.Core.Follow.FollowedCulture> Cultures { get; private set; } = [];
    /// <summary>What became public in the last 30 days from the artists and cultures the fan follows.</summary>
    public IReadOnlyList<KreyolMusic.Core.Alerts.NewItem> New { get; private set; } = [];
    /// <summary>Upcoming events the fan said they are going to.</summary>
    public IReadOnlyList<GoingEvent> Going { get; private set; } = [];
    /// <summary>Null while credits are switched off.</summary>
    public int? Credits { get; private set; }
    public Member Member { get; private set; } = null!;
    public Site? Site { get; private set; }
    public MemberLocation Location { get; private set; } = MemberLocation.None;
    public IReadOnlyList<string> Genres { get; private set; } = [];
    public MemberCompany Company { get; private set; } = MemberCompany.Personal;
    public DateTimeOffset Now { get; } = DateTimeOffset.UtcNow;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var member = User.MemberId() is { } id ? await store.GetMemberByIdAsync(id, ct) : null;
        if (member is null)
        {
            cookies.Clear(HttpContext);
            return Redirect(SiteUrls.SignIn(Lang));
        }
        if (member.Status == MemberStatus.Pending) return Redirect(SiteUrls.Join(Lang));

        Member = member;
        Site = member.SiteId is { } s ? await sites.FindAsync(s, ct) : null;
        Following = await follows.MineAsync(member.MemberId, ct);
        Cultures = await follows.MyCulturesAsync(member.MemberId, ct);
        if (Following.Count + Cultures.Count > 0)
            New = await alerts.ListNewAsync(member.MemberId, Lang, time.GetUtcNow().AddDays(-30), time.GetUtcNow(), 8, false, ct);
        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        Going = (await going.MineAsync(member.MemberId, Lang, ct)).Where(e => e.IsLive && e.LastDay >= today).ToList();
        Location = await store.GetLocationAsync(member.MemberId, ct);
        Genres = await store.GetGenresAsync(member.MemberId, ct);
        Company = await store.GetCompanyAsync(member.MemberId, ct);
        Credits = await credits.BalanceAsync(Member.MemberId, time.GetUtcNow(), ct);
        Meta = new PageMeta { Title = T("account.title") + " | Kreyol Music", CanonicalPath = SiteUrls.Account(Lang), NoIndex = true };
        return Page();
    }
}
