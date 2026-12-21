using KreyolMusic.Web.Infrastructure;

namespace KreyolMusic.Web.Pages;

public sealed class NotFoundModel : SitePageModel
{
    public void OnGet()
    {
        if (HttpContext.Features.Get<Microsoft.AspNetCore.Diagnostics.IStatusCodeReExecuteFeature>() is null)
            Response.StatusCode = StatusCodes.Status404NotFound;
        Meta = new PageMeta { Title = T("notfound.title") + " | Kreyol Music", CanonicalPath = "/not-found", NoIndex = true };
    }
}
