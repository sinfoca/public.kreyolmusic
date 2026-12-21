using KreyolMusic.Core.Content;
using KreyolMusic.Core.Radio;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Radio;

/// <summary>Kreyol Music Radio, /{lang}/radio: the live player, what's playing, the station's radio
/// shows and the mobile apps.</summary>
public sealed class IndexModel(RadioOptions radio, IRadioShowRepository shows, SiteRegistry sites, StorageOptions storage)
    : SitePageModel
{
    public RadioOptions Radio => radio;
    public IReadOnlyList<RadioShow> Shows { get; private set; } = [];
    public IReadOnlyList<Site> Sites { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        // Without a language the choice comes from the cookie or browser, so it can't be permanent.
        if (!Languages.IsSupported(RouteLang)) return Redirect(SiteUrls.Radio(Lang));

        Shows = await shows.GetRadioShowsAsync(ct);
        Sites = await sites.AllAsync(ct);
        var meta = new PageMeta
        {
            Title = T("radio.title") + " | Kreyol Music",
            Description = T("radio.lead"),
            CanonicalPath = SiteUrls.Radio(Lang),
            ImageUrl = MediaUrls.Resolve(storage, storage.DefaultShareImage),
            JsonLd = JsonLd.RadioStation(storage.SiteBaseUrl, SiteUrls.Radio(Lang), T("radio.title"), T("radio.lead")),
        };
        AddLanguageAlternates(meta, SiteUrls.Radio);
        Meta = meta;
        return Page();
    }
}
