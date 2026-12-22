using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace KreyolMusic.Web.Pages.Fans;

[EnableRateLimiting("fan-auth")]
public sealed class VerifyModel(FanAuthService auth, FanCookies cookies) : SitePageModel
{
    [BindProperty] public string? Code { get; set; }
    public string? Email { get; private set; }
    public string? Error { get; private set; }

    /// <summary>The code can no longer be used; only "send a new code" is offered.</summary>
    public bool MustRestart { get; private set; }

    public IActionResult OnGet()
    {
        Email = TempData.Peek(SignInModel.EmailKey) as string;
        if (Email is null) return Redirect(SiteUrls.SignIn(Lang));
        SetMeta();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        Email = TempData.Peek(SignInModel.EmailKey) as string;
        if (Email is null) return Redirect(SiteUrls.SignIn(Lang));

        var result = await auth.VerifyCodeAsync(Email, Code, Lang, HttpContext.ClientIp(), HttpContext.UserAgent(), ct);
        if (result.Outcome == VerifyCodeOutcome.SignedIn)
        {
            var returnUrl = TempData[SignInModel.ReturnKey] as string;
            TempData.Remove(SignInModel.EmailKey);
            cookies.Write(HttpContext, result.Tokens!);
            if (result.IsNewMember)
            {
                // New members complete their profile first, then go where they were heading.
                TempData[SignInModel.ReturnKey] = returnUrl;
                return Redirect(SiteUrls.Join(Lang));
            }
            return Redirect(returnUrl ?? SiteUrls.Account(Lang));
        }

        (Error, MustRestart) = result.Outcome switch
        {
            VerifyCodeOutcome.Invalid => (T("verify.invalid"), false),
            VerifyCodeOutcome.TooManyAttempts => (T("verify.tooMany"), true),
            VerifyCodeOutcome.Suspended => (T("signin.suspended"), true),
            _ => (T("verify.noCode"), true),
        };
        SetMeta();
        return Page();
    }

    private void SetMeta() => Meta = new PageMeta
    {
        Title = T("verify.title") + " | Kreyol Music",
        CanonicalPath = SiteUrls.SignInVerify(Lang),
        NoIndex = true,
    };
}
