using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace KreyolMusic.Web.Pages.Fans;

[EnableRateLimiting("fan-auth")]
public sealed class SignInModel(FanAuthService auth) : SitePageModel
{
    public const string EmailKey = "fan_email";
    public const string ReturnKey = "fan_return";

    [BindProperty] public string? Email { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }
    public string? Error { get; private set; }

    public IActionResult OnGet()
    {
        if (User.Identity?.IsAuthenticated == true) return Redirect(SiteUrls.Account(Lang));
        SetMeta();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        var outcome = await auth.RequestCodeAsync(Email, Lang, HttpContext.ClientIp(), HttpContext.UserAgent(), ct);
        if (outcome == RequestCodeOutcome.Sent)
        {
            // Kept in TempData (an encrypted cookie), never in the URL.
            TempData[EmailKey] = FanCrypto.NormalizeEmail(Email);
            TempData[ReturnKey] = SafeReturnUrl(ReturnUrl);
            return Redirect(SiteUrls.SignInVerify(Lang));
        }
        Error = outcome switch
        {
            RequestCodeOutcome.InvalidEmail => T("signin.invalidEmail"),
            RequestCodeOutcome.TooManyRequests => T("signin.tooMany"),
            RequestCodeOutcome.SendFailed => T("signin.sendFailed"),
            _ => T("signin.suspended"),
        };
        SetMeta();
        return Page();
    }

    /// <summary>Only same-site paths are allowed as a return address.</summary>
    internal static string? SafeReturnUrl(string? url) =>
        !string.IsNullOrEmpty(url) && url.StartsWith('/') && !url.StartsWith("//") && !url.StartsWith("/\\") ? url : null;

    private void SetMeta() => Meta = new PageMeta
    {
        Title = T("signin.title") + " | Kreyol Music",
        CanonicalPath = SiteUrls.SignIn(Lang),
        NoIndex = true,
    };
}
