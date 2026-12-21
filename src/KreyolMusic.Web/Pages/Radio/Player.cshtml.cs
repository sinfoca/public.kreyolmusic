using KreyolMusic.Core.Radio;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Radio;

/// <summary>The pop-out player, /{lang}/radio/player: a small window that keeps playing while the visitor
/// browses the site in the main window. Not indexed; its canonical is the radio page.</summary>
public sealed class PlayerModel(RadioOptions radio) : SitePageModel
{
    public RadioOptions Radio => radio;

    public IActionResult OnGet()
    {
        Meta = new PageMeta
        {
            Title = T("radio.title") + " | Kreyol Music",
            CanonicalPath = SiteUrls.Radio(Lang),
            NoIndex = true,
        };
        return Page();
    }
}
