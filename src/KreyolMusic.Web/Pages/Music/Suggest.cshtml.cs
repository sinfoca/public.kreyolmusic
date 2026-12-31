using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace KreyolMusic.Web.Pages.Music;

/// <summary>/{lang}/music/suggest?q=[&amp;label=]: the list suggest.js puts under a music search box. Answered from
/// <see cref="SongCatalog"/>, so typing costs no database query.</summary>
[EnableRateLimiting("feed")]
public sealed class SuggestModel(SongCatalog catalog) : SitePageModel
{
    public string Query { get; private set; } = "";
    public SongCatalog.Found Found { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(string? q, int label, CancellationToken ct)
    {
        Response.Headers["X-Robots-Tag"] = "noindex";
        if (MusicSearch.Clean(q) is not { } query) return new EmptyResult();
        Query = query;
        Found = (await catalog.GetAsync(ct)).Search(query, label, songs: 5, artists: 3, albums: 3);
        return Page();
    }
}
