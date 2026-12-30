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
[RequestFormLimits(MultipartBodyLengthLimit = 2 * 1024 * 1024)]
[RequestSizeLimit(2 * 1024 * 1024)]
public sealed class JoinModel(IFanStore store, FanAuthService auth, FanCookies cookies, SiteRegistry sites,
    KreyolMusic.Core.Alerts.IAlertStore alerts, TimeProvider time) : SitePageModel
{
    [BindProperty] public string? DisplayName { get; set; }
    [BindProperty] public string? PreferredLang { get; set; }
    [BindProperty] public int? SiteId { get; set; }
    [BindProperty] public bool AcceptTerms { get; set; }
    [BindProperty] public string? CountryCode { get; set; }
    [BindProperty] public string? Region { get; set; }
    [BindProperty] public string? City { get; set; }
    [BindProperty] public string? TimeZone { get; set; }
    [BindProperty] public IFormFile? Photo { get; set; }
    [BindProperty] public bool RemovePhoto { get; set; }
    [BindProperty] public List<string> FavoriteGenres { get; set; } = [];
    [BindProperty] public string? AccountKind { get; set; }
    [BindProperty] public string? CompanyName { get; set; }
    [BindProperty] public string? TaxNumber { get; set; }
    [BindProperty] public string? BillingAddress { get; set; }
    [BindProperty] public string? BillingEmail { get; set; }
    public bool IsBusiness => AccountKind == AccountType.Business;
    /// <summary>Asked once, when joining, apart from the terms and never ticked in advance.</summary>
    [BindProperty] public bool Weekly { get; set; }
    public EmailAsk? WeeklyAsk { get; private set; }
    public Guid MemberId { get; private set; }
    public bool HasPhoto { get; private set; }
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
        FavoriteGenres = [.. await store.GetGenresAsync(member.MemberId, ct)];
        var company = await store.GetCompanyAsync(member.MemberId, ct);
        AccountKind = company.IsBusiness ? AccountType.Business : AccountType.Personal;
        (CompanyName, TaxNumber, BillingAddress, BillingEmail) = (company.CompanyName, company.TaxNumber, company.BillingAddress, company.BillingEmail);
        await LoadAsync(member, ct);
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
        var companyName = Clean(CompanyName, 120);
        var billingEmail = string.IsNullOrWhiteSpace(BillingEmail) ? null : StoreRules.CleanEmail(BillingEmail);
        if (Error is null && IsBusiness && companyName is not { Length: >= 2 }) Error = T("join.companyRequired");
        else if (Error is null && IsBusiness && !string.IsNullOrWhiteSpace(BillingEmail) && billingEmail is null)
            Error = T("join.badBillingEmail");
        byte[]? photo = null;
        string? photoType = null;
        if (Error is null && Photo is { Length: > 0 })
        {
            using var ms = new MemoryStream();
            if (Photo.Length <= StoreRules.MaxPhotoBytes) await Photo.CopyToAsync(ms, ct);
            photo = ms.ToArray();
            photoType = Photo.Length <= StoreRules.MaxPhotoBytes ? StoreRules.SniffImage(photo) : null;
            if (photoType is null) Error = T("join.badPhoto");
        }
        if (Error is not null)
        {
            TermsAccepted = member.TermsAcceptedAt is not null;
            await LoadAsync(member, ct);
            return Page();
        }

        var lang = Languages.IsSupported(PreferredLang) ? PreferredLang! : Lang;
        await store.CompleteProfileAsync(member.MemberId, name!, lang, site?.SiteId, time.GetUtcNow(), ct);
        if (Weekly && await WeeklyAskAsync(member, ct) is { } ask)
            await alerts.SetPreferenceAsync(member.MemberId, ask.List, true, ask.Wording, SiteUrls.Join(Lang), HttpContext.ClientIp(), time.GetUtcNow(), ct);
        // Where they live is optional; anything not recognized is left out rather than refused.
        var country = StoreRules.CleanCountry(CountryCode);
        await store.SaveLocationAsync(member.MemberId, new MemberLocation(country, Regions.Clean(country, Region),
            country is null ? null : StoreRules.CleanCity(City), TimeZones.Clean(TimeZone)), time.GetUtcNow(), ct);
        await store.SaveCompanyAsync(member.MemberId, IsBusiness
            ? new MemberCompany(true, companyName, Clean(TaxNumber, 40), Clean(BillingAddress, 300), billingEmail)
            : MemberCompany.Personal, time.GetUtcNow(), ct);
        await store.SaveGenresAsync(member.MemberId, Genres.Clean(FavoriteGenres), time.GetUtcNow(), ct);
        if (photo is not null) await store.SavePhotoAsync(member.MemberId, photo, photoType, time.GetUtcNow(), ct);
        else if (RemovePhoto) await store.SavePhotoAsync(member.MemberId, null, null, time.GetUtcNow(), ct);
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

    private async Task<EmailAsk?> WeeklyAskAsync(Member member, CancellationToken ct) =>
        member.TermsAcceptedAt is null && await alerts.GetSettingsAsync(time.GetUtcNow(), ct) is { IsOpen: true } s
            ? new EmailAsk(Lang, KreyolMusic.Core.Alerts.EmailList.Weekly, false, s.MailingAddress!, SiteUrls.Join(Lang)) : null;

    private static string? Clean(string? s, int max)
    {
        var t = s?.Trim();
        return string.IsNullOrEmpty(t) ? null : t.Length > max ? t[..max] : t;
    }

    private async Task LoadAsync(Member member, CancellationToken ct)
    {
        MemberId = member.MemberId;
        HasPhoto = (await store.GetAvatarAsync(member.MemberId, ct))?.Image is not null;
        WeeklyAsk = await WeeklyAskAsync(member, ct);
        Sites = await sites.AllAsync(ct);
        Meta = new PageMeta { Title = T("join.title") + " | Kreyol Music", CanonicalPath = SiteUrls.Join(Lang), NoIndex = true };
    }
}
