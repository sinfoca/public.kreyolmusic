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
    KreyolMusic.Core.Follow.IFollowRepository follows) : SitePageModel
{
    public IReadOnlyList<KreyolMusic.Core.Follow.FollowedArtist> Following { get; private set; } = [];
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
        Location = await store.GetLocationAsync(member.MemberId, ct);
        Genres = await store.GetGenresAsync(member.MemberId, ct);
        Company = await store.GetCompanyAsync(member.MemberId, ct);
        Meta = new PageMeta { Title = T("account.title") + " | Kreyol Music", CanonicalPath = SiteUrls.Account(Lang), NoIndex = true };
        return Page();
    }
}
