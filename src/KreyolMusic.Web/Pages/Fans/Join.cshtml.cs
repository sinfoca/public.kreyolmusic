using KreyolMusic.Core.Content;
using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Market;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Fans;

/// <summary>Profile step after the first sign-in, and the "edit profile" page afterwards.</summary>
[Authorize]
public sealed class JoinModel(IFanStore store, FanAuthService auth, FanCookies cookies, SiteRegistry sites,
    TimeProvider time) : SitePageModel
{
    [BindProperty] public string? DisplayName { get; set; }
    [BindProperty] public string? PreferredLang { get; set; }
    [BindProperty] public int? SiteId { get; set; }
    [BindProperty] public bool AcceptTerms { get; set; }
    [BindProperty] public string? CountryCode { get; set; }
    [BindProperty] public string? Region { get; set; }
    [BindProperty] public string? City { get; set; }
    [BindProperty] public string? TimeZone { get; set; }
    /// <summary>True once the fan has accepted the terms, so the edit form doesn't ask again.</summary>
    public bool TermsAccepted { get; private set; }
    public DateTimeOffset Now => time.GetUtcNow();

    public IReadOnlyList<Site> Sites { get; private set; } = [];
    public string? Error { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var member = await CurrentMemberAsync(ct);
        if (member is null) return SignOutAndRestart();
        DisplayName = member.DisplayName;
        PreferredLang = member.Lang;
        SiteId = member.SiteId;
        (CountryCode, Region, City, TimeZone) = await store.GetLocationAsync(member.MemberId, ct);
        TermsAccepted = member.TermsAcceptedAt is not null;
        await LoadAsync(ct);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        var member = await CurrentMemberAsync(ct);
        if (member is null) return SignOutAndRestart();

        var name = DisplayName?.Trim();
        var site = SiteId is { } id ? await sites.FindAsync(id, ct) : null;
        if (name is null || name.Length is < 2 or > 60) Error = T("join.nameRequired");
        else if (!AcceptTerms && member.TermsAcceptedAt is null) Error = T("join.termsRequired");
        if (Error is not null)
        {
            TermsAccepted = member.TermsAcceptedAt is not null;
            await LoadAsync(ct);
            return Page();
        }

        var lang = Languages.IsSupported(PreferredLang) ? PreferredLang! : Lang;
        await store.CompleteProfileAsync(member.MemberId, name!, lang, site?.SiteId, time.GetUtcNow(), ct);
        // Where they live is optional; anything not recognized is left out rather than refused.
        var country = StoreRules.CleanCountry(CountryCode);
        await store.SaveLocationAsync(member.MemberId, new MemberLocation(country, Regions.Clean(country, Region),
            country is null ? null : StoreRules.CleanCity(City), TimeZones.Clean(TimeZone)), time.GetUtcNow(), ct);
        var updated = await store.GetMemberByIdAsync(member.MemberId, ct);
        cookies.Write(HttpContext, await auth.ReissueAsync(updated!, cookies.CurrentRefreshToken(HttpContext),
            HttpContext.ClientIp(), HttpContext.UserAgent(), ct));
        return Redirect(SignInModel.SafeReturnUrl(TempData[SignInModel.ReturnKey] as string) ?? SiteUrls.Account(lang));
    }

    private async Task<Member?> CurrentMemberAsync(CancellationToken ct) =>
        User.MemberId() is { } id ? await store.GetMemberByIdAsync(id, ct) : null;

    private IActionResult SignOutAndRestart()
    {
        cookies.Clear(HttpContext);
        return Redirect(SiteUrls.SignIn(Lang));
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        Sites = await sites.AllAsync(ct);
        Meta = new PageMeta { Title = T("join.title") + " | Kreyol Music", CanonicalPath = SiteUrls.Join(Lang), NoIndex = true };
    }
}
