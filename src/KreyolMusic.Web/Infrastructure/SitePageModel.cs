using KreyolMusic.Core.Routing;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>Base for every public page: knows the URL language and carries the page's metadata.</summary>
public abstract class SitePageModel : PageModel
{
    [BindProperty(SupportsGet = true, Name = "lang")]
    public string? RouteLang { get; set; }

    public string Lang => Languages.IsSupported(RouteLang) ? RouteLang! : HttpContext.CurrentLang();

    public PageMeta? Meta
    {
        get => ViewData[PageMeta.ViewDataKey] as PageMeta;
        set => ViewData[PageMeta.ViewDataKey] = value;
    }

    public string T(string key) => UiText.Get(Lang, key);
    public string T(string key, params object[] args) => UiText.Format(Lang, key, args);

    /// <summary>Same path in every language, for pages whose URL differs only by the language segment.</summary>
    protected void AddLanguageAlternates(PageMeta meta, Func<string, string> pathFor)
    {
        foreach (var l in Languages.All) meta.Alternates[l] = pathFor(l);
        meta.XDefaultPath = pathFor(Languages.Default);
    }
}
