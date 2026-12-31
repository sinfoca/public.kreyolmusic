using System.Security.Claims;
using KreyolMusic.Core.Admin;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>The admin's two cookies. "Admin" is the session, given only after the second step. "AdminStep" says that the
/// password was right: it lasts 10 minutes and opens nothing but the code and set-up pages.</summary>
public static class AdminAuth
{
    public const string SchemeName = "Admin";
    public const string StepScheme = "AdminStep";
    public const string Policy = "admin";
    private const string StampClaim = "stamp";
    private const string SecretClaim = "secret";
    private const string ReplaceClaim = "replace";

    /// <summary>Between the password and the code. Secret is the authenticator secret being set up; Replace is true when they
    /// already have an authenticator app and proved it, so a new one may take its place.</summary>
    public sealed record Step(Guid UserId, string? Secret, bool Replace);

    public static async Task SignInAsync(HttpContext ctx, AdminUser admin, Guid stamp)
    {
        await ctx.SignOutAsync(StepScheme);
        await ctx.SignInAsync(SchemeName, Principal(SchemeName, admin.UserId, new(ClaimTypes.Email, admin.Email), new(StampClaim, stamp.ToString())));
    }

    public static async Task SignOutAsync(HttpContext ctx)
    {
        await ctx.SignOutAsync(StepScheme);
        await ctx.SignOutAsync(SchemeName);
    }

    public static Task StartStepAsync(HttpContext ctx, Step step)
    {
        var claims = new List<Claim>();
        if (step.Secret is not null) claims.Add(new(SecretClaim, step.Secret));
        if (step.Replace) claims.Add(new(ReplaceClaim, "true"));
        return ctx.SignInAsync(StepScheme, Principal(StepScheme, step.UserId, [.. claims]));
    }

    public static async Task<Step?> StepAsync(HttpContext ctx)
    {
        var result = await ctx.AuthenticateAsync(StepScheme);
        return result.Succeeded && Guid.TryParse(result.Principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
            ? new(id, result.Principal.FindFirstValue(SecretClaim), result.Principal.HasClaim(ReplaceClaim, "true")) : null;
    }

    /// <summary>Ends a session made before two-factor was set up, or before a password or two-factor change.</summary>
    public static async Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        var store = context.HttpContext.RequestServices.GetRequiredService<IAdminSecurityStore>();
        if (Guid.TryParse(context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
            && Guid.TryParse(context.Principal?.FindFirstValue(StampClaim), out var stamp)
            && await store.GetAsync(id, context.HttpContext.RequestAborted) is { IsEnrolled: true } security
            && security.SessionStamp == stamp) return;
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(SchemeName);
    }

    /// <summary>Only an /admin page of this site.</summary>
    public static string SafeReturn(string? r) =>
        r is not null && (r == "/admin" || r.StartsWith("/admin/", StringComparison.Ordinal)) && !r.StartsWith("/admin/sign-", StringComparison.Ordinal)
            && !r.Contains("//") && !r.Contains('\\') ? r : "/admin";

    private static ClaimsPrincipal Principal(string scheme, Guid userId, params Claim[] claims) =>
        new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId.ToString()), .. claims], scheme));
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
