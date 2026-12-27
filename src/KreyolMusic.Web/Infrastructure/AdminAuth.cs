using System.Security.Claims;
using KreyolMusic.Core.Admin;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace KreyolMusic.Web.Infrastructure;

public static class AdminAuth
{
    public const string SchemeName = "Admin";
    public const string Policy = "admin";

    public static Task SignInAsync(HttpContext ctx, AdminUser admin) =>
        ctx.SignInAsync(SchemeName, new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, admin.UserId.ToString()), new Claim(ClaimTypes.Email, admin.Email)],
            AdminAuth.SchemeName)));

    public static Task SignOutAsync(HttpContext ctx) => ctx.SignOutAsync(SchemeName);
}

/// <summary>The signed-in admin, loaded from the database once per request. A profile that is no longer
/// an admin, or an access change, applies on the next page.</summary>
public sealed class CurrentAdmin(IHttpContextAccessor http, IAdminStore store)
{
    private AdminUser? _admin;
    private bool _loaded;

    public async Task<AdminUser?> GetAsync(CancellationToken ct = default)
    {
        if (_loaded) return _admin;
        _loaded = true;
        var ctx = http.HttpContext;
        if (ctx is null) return null;
        var result = await ctx.AuthenticateAsync(AdminAuth.SchemeName);
        if (result.Succeeded && Guid.TryParse(result.Principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id))
            _admin = await store.GetAsync(id, ct);
        return _admin;
    }
}

/// <summary>Base for /admin pages: loads the admin, signs out a session whose profile is no longer an admin,
/// and keeps the pages out of search engines and caches.</summary>
public abstract class AdminPageModel(CurrentAdmin current) : PageModel
{
    public AdminUser Admin { get; private set; } = null!;
    public string Title { get; protected set; } = "Admin";

    public override async Task OnPageHandlerExecutionAsync(Microsoft.AspNetCore.Mvc.Filters.PageHandlerExecutingContext context,
        Microsoft.AspNetCore.Mvc.Filters.PageHandlerExecutionDelegate next)
    {
        Response.Headers.CacheControl = "no-store";
        Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
        var admin = await current.GetAsync(HttpContext.RequestAborted);
        if (admin is null)
        {
            await AdminAuth.SignOutAsync(HttpContext);
            context.Result = RedirectToPage("/Admin/SignIn");
            return;
        }
        Admin = admin;
        if (RequiredSection is { } s && !admin.Can(s) || RequiresOwner && !admin.IsOwner)
        {
            SetFlash(RequiresOwner ? "Only owners can open that page." : $"You don't have access to {AdminSections.Label(RequiredSection!)}.");
            context.Result = Redirect("/admin");
            return;
        }
        await next();
    }

    /// <summary>The section this page manages, if any.</summary>
    protected virtual string? RequiredSection => null;
    protected virtual bool RequiresOwner => false;

    public string? Flash => TempData["admin.flash"] as string;
    protected void SetFlash(string text) => TempData["admin.flash"] = text;
}
