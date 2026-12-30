using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Playlists;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace KreyolMusic.Web.Pages.Playlists;

/// <summary>/{lang}/account/playlists/songs/{id}: the edit page's "Add songs" part alone, for playlist-edit.js. It is
/// asked for while the fan types, so it has the limit for reads instead of the edit page's limit for changes.</summary>
[Authorize]
[EnableRateLimiting("feed")]
public sealed class SongsModel(IPlaylistStore playlists, SongCatalog catalog, CurrentFan current, TimeProvider time) : SitePageModel
{
    public SongPicker Picker { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(long id, CancellationToken ct)
    {
        var me = await current.GetAsync(ct);
        if (me is null || me.Status == MemberStatus.Pending) return Forbid();
        if (await playlists.GetAsync(id, me.MemberId, ct) is not { IsMine: true }) return NotFound();
        Picker = await SongPicker.LoadAsync(catalog, this, id, await playlists.TracksAsync(id, ct), time.GetUtcNow(), ct);
        return Page();
    }
}
