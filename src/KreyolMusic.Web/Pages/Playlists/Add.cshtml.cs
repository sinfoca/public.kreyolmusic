using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Playlists;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace KreyolMusic.Web.Pages.Playlists;

/// <summary>/{lang}/playlists/add?track=: where the + beside a song leads. Puts it in one of the fan's playlists or
/// a new one, then returns to the page it was on. Signed-out visitors sign in first and come back here.</summary>
[Authorize]
[EnableRateLimiting("fan-write")]
public sealed class AddModel(IPlaylistStore playlists, CurrentFan current, TimeProvider time) : SitePageModel
{
    [BindProperty(SupportsGet = true, Name = "track")] public int TrackId { get; set; }
    [BindProperty(SupportsGet = true, Name = "back")] public string? Back { get; set; }

    public PlaylistTrack Song { get; private set; } = null!;
    public IReadOnlyList<Playlist> Mine { get; private set; } = [];
    public string? Error { get; private set; }
    public string? NewTitle { get; private set; }
    public string BackUrl { get; private set; } = "";

    public async Task<IActionResult> OnGetAsync(CancellationToken ct) => await GuardAsync(ct) ?? Page();

    public async Task<IActionResult> OnPostAsync(long? playlist, string? title, CancellationToken ct)
    {
        if (await GuardAsync(ct) is { } stop) return stop;
        var (me, now) = (User.MemberId()!.Value, time.GetUtcNow());
        var id = playlist;
        if (id is null)
        {
            NewTitle = title;
            var (created, saved) = await playlists.SaveAsync(me, null, title, null, shared: true, now, ct);
            if (saved == PlaylistOutcome.NotAllowed) return Forbid();
            if (saved != PlaylistOutcome.Ok)
            {
                Error = saved == PlaylistOutcome.TooMany ? T("playlists.tooMany", PlaylistRules.MaxPlaylists)
                    : T("playlists.bad", PlaylistRules.MaxTitle, PlaylistRules.MaxDescription);
                return Page();
            }
            id = created;
        }
        var outcome = await playlists.AddTrackAsync(me, id!.Value, TrackId, now, ct);
        if (outcome == PlaylistOutcome.NotFound) return NotFound();
        if (outcome == PlaylistOutcome.Full) { Error = T("playlists.full", PlaylistRules.MaxTracks); return Page(); }
        var name = playlist is null ? title!.Trim() : Mine.First(p => p.PlaylistId == playlist).Title;
        TempData["site.flash"] = T("playlists.added", Song.Title, name);
        // A new playlist opens, so the fan can go on filling and share it; otherwise back to the music.
        return Redirect(playlist is null ? SiteUrls.PlaylistEdit(Lang, id) : BackUrl);
    }

    private async Task<IActionResult?> GuardAsync(CancellationToken ct)
    {
        var me = await current.GetAsync(ct);
        if (me is null) return Redirect(SiteUrls.SignIn(Lang));
        if (me.Status == MemberStatus.Pending) return Redirect(SiteUrls.Join(Lang));
        if (await playlists.GetTrackAsync(TrackId, ct) is not { } song) return NotFound();
        Song = song;
        if (!Url.IsLocalUrl(Back)) Back = null;
        BackUrl = Back ?? SiteUrls.Release(Lang, song.Release.ReleaseId, song.Release.Slug);
        Mine = await playlists.MineAsync(me.MemberId, TrackId, ct);
        Meta = new PageMeta { Title = T("playlists.addTo") + " | Kreyol Music", CanonicalPath = $"/{Lang}/playlists/add", NoIndex = true };
        return null;
    }
}
