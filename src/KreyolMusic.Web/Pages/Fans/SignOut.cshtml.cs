using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Fans;

/// <summary>POST only (with antiforgery), so a link or image can't sign a fan out.</summary>
public sealed class SignOutModel(FanAuthService auth, FanCookies cookies) : SitePageModel
{
    public IActionResult OnGet() => Redirect(SiteUrls.Account(Lang));

    public async Task<IActionResult> OnPostAsync([FromQuery] bool everywhere, CancellationToken ct)
    {
        await auth.SignOutAsync(Request.Cookies[FanCookies.Refresh], everywhere, User.MemberId(),
            HttpContext.ClientIp(), HttpContext.UserAgent(), ct);
        cookies.Clear(HttpContext);
        return Redirect(SiteUrls.Home(Lang));
    }
}
