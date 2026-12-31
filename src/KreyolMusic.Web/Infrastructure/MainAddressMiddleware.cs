namespace KreyolMusic.Web.Infrastructure;

/// <summary>Once Email:SiteUrl says the site has its own address (https://kreyolmusic.com), sends visitors of
/// www.kreyolmusic.com and of the app's Azure address to the same page there, so a sign-in, a shared link and a search
/// result all use one address. Until then every address answers. Forms already open still post where they are, and
/// Azure's health check and the deployment's version check are always answered in place.</summary>
public sealed class MainAddressMiddleware(RequestDelegate next, EmailLinks links, IConfiguration config)
{
    private readonly Uri? _main = config["Email:SiteUrl"] is { Length: > 0 } && Uri.TryCreate(links.BaseUrl, UriKind.Absolute, out var uri)
        && !IsAzure(uri.Host) ? uri : null;

    private static bool IsAzure(string host) => host.EndsWith(".azurewebsites.net", StringComparison.OrdinalIgnoreCase);

    public Task InvokeAsync(HttpContext ctx)
    {
        var request = ctx.Request;
        if (_main is null || !HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method)
            || request.Path == "/health" || request.Path == "/version"
            || !IsAzure(request.Host.Host) && !string.Equals(request.Host.Host, "www." + _main.Host, StringComparison.OrdinalIgnoreCase))
            return next(ctx);

        // Browsers keep a permanent redirect for good unless told otherwise; an hour leaves room to undo the move.
        ctx.Response.Headers.CacheControl = "public, max-age=3600";
        ctx.Response.Redirect(_main.GetLeftPart(UriPartial.Authority) + request.PathBase.ToUriComponent() + request.Path.ToUriComponent()
            + request.QueryString.ToUriComponent(), permanent: true);
        return Task.CompletedTask;
    }
}
