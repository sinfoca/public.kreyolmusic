using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Playlists;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace KreyolMusic.Web.Pages.Playlists;

/// <summary>/{lang}/account/playlists/edit[/{id}]: names a new playlist, or changes one: its name, who can open it,
/// its songs and their order. ?q=, ?artist=, ?artists=all and ?mix= choose the songs offered (SongPicker).</summary>
[Authorize]
[EnableRateLimiting("fan-write")]
public sealed class EditModel(IPlaylistStore playlists, SongCatalog catalog, CurrentFan current,
    TimeProvider time) : SitePageModel
{
    [BindProperty] public string? Title { get; set; }
    [BindProperty] public string? Description { get; set; }
    [BindProperty] public bool Shared { get; set; } = true;

    public Playlist? Existing { get; private set; }
    public IReadOnlyList<PlaylistTrack> Tracks { get; private set; } = [];
    /// <summary>The songs to choose from; null while the playlist has no name yet.</summary>
    public SongPicker? Picker { get; private set; }
    public string? Error { get; private set; }
    public string ShareUrl { get; private set; } = "";

    public async Task<IActionResult> OnGetAsync(long? id, CancellationToken ct)
    {
        if (await GuardAsync(id, ct) is { } stop) return stop;
        if (Existing is { } p)
            (Title, Description, Shared) = (p.Title, p.Description, p.Visibility == PlaylistRules.Shared);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(long? id, CancellationToken ct)
    {
        if (await GuardAsync(id, ct) is { } stop) return stop;
        var (saved, outcome) = await playlists.SaveAsync(User.MemberId()!.Value, id, Title, Description, Shared, time.GetUtcNow(), ct);
        switch (outcome)
        {
            case PlaylistOutcome.Ok:
                if (id is not null) TempData["site.flash"] = T("playlists.saved");
                return Redirect(SiteUrls.PlaylistEdit(Lang, saved));
            case PlaylistOutcome.NotFound: return NotFound();
            case PlaylistOutcome.NotAllowed: return Forbid();
            case PlaylistOutcome.TooMany: Error = T("playlists.tooMany", PlaylistRules.MaxPlaylists); break;
            default: Error = T("playlists.bad", PlaylistRules.MaxTitle, PlaylistRules.MaxDescription); break;
        }
        return Page();
    }

    /// <summary>The buttons beside each song: add, remove, up, down.</summary>
    public async Task<IActionResult> OnPostSongAsync(long id, int track, string? action, CancellationToken ct)
    {
        if (await GuardAsync(id, ct) is { } stop) return stop;
        var (me, now) = (User.MemberId()!.Value, time.GetUtcNow());
        switch (action)
        {
            case "add":
                var outcome = await playlists.AddTrackAsync(me, id, track, now, ct);
                if (outcome == PlaylistOutcome.NotFound) return NotFound();
                if (outcome == PlaylistOutcome.Full) TempData["site.flash"] = T("playlists.full", PlaylistRules.MaxTracks);
                break;
            case "remove": await playlists.RemoveTrackAsync(me, id, track, now, ct); break;
            case "up": await playlists.MoveTrackAsync(me, id, track, up: true, now, ct); break;
            case "down": await playlists.MoveTrackAsync(me, id, track, up: false, now, ct); break;
            default: return BadRequest();
        }
        // Back to where the fan was: still choosing songs after adding, else at the playlist's songs.
        return Redirect(SiteUrls.PlaylistEdit(Lang, id) + Picker!.Here + (action == "add" ? "#add" : "#songs"));
    }

    public async Task<IActionResult> OnPostDeleteAsync(long id, CancellationToken ct)
    {
        if (await GuardAsync(id, ct) is { } stop) return stop;
        if (await playlists.DeleteAsync(User.MemberId()!.Value, id, ct)) TempData["site.flash"] = T("playlists.deleted");
        return Redirect(SiteUrls.MyPlaylists(Lang));
    }

    private async Task<IActionResult?> GuardAsync(long? id, CancellationToken ct)
    {
        var me = await current.GetAsync(ct);
        if (me is null) return Redirect(SiteUrls.SignIn(Lang));
        if (me.Status == MemberStatus.Pending) return Redirect(SiteUrls.Join(Lang));
        if (id is { } playlistId)
        {
            Existing = await playlists.GetAsync(playlistId, me.MemberId, ct);
            if (Existing is not { IsMine: true }) return NotFound();
            Tracks = await playlists.TracksAsync(playlistId, ct);
            Picker = await SongPicker.LoadAsync(catalog, this, playlistId, Tracks, time.GetUtcNow(), ct);
            ShareUrl = HttpContext.Origin() + SiteUrls.Playlist(Lang, playlistId, Existing.Slug);
        }
        Meta = new PageMeta
        {
            Title = (Existing?.Title ?? T("playlists.create")) + " | Kreyol Music",
            CanonicalPath = SiteUrls.PlaylistEdit(Lang, id), NoIndex = true,
        };
        return null;
    }
}
