using System.Text.Json;
using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Playlists;
using KreyolMusic.Core.Routing;
using KreyolMusic.Web.Infrastructure;
using KreyolMusic.Web.Pages.Fans;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace KreyolMusic.Web.Pages.Playlists;

/// <summary>/{lang}/playlists/copy?from=: "Start from this playlist". Anyone names a list and picks its songs; a visitor
/// who isn't signed in does that only to save, and what they chose waits in PendingPosts until they are back.</summary>
[EnableRateLimiting("fan-write")]
public sealed class CopyModel(IPlaylistStore playlists, CurrentFan current, PendingPosts pending, TimeProvider time) : SitePageModel
{
    private sealed record Choice(long From, string Title, int[] Tracks);
    private const string Action = "playlist-copy";

    [BindProperty(SupportsGet = true, Name = "from")] public long From { get; set; }

    public Playlist Source { get; private set; } = null!;
    public IReadOnlyList<PlaylistTrack> Songs { get; private set; } = [];
    public string? NewTitle { get; private set; }
    public string? Error { get; private set; }
    public bool SignedIn => User.MemberId() is not null;
    private int[]? _picked; // null: all of them

    public bool Picked(int trackId) => _picked is null || _picked.Contains(trackId);

    private string BasePath => $"/{Lang}/playlists/copy";
    private string ResumePath => SiteUrls.PlaylistCopy(Lang, From) + "&handler=resume";

    public async Task<IActionResult> OnGetAsync(CancellationToken ct) => await LoadAsync(ct) ? Page() : NotFound();

    public async Task<IActionResult> OnPostAsync(string? title, int[]? tracks, CancellationToken ct)
    {
        if (!await LoadAsync(ct)) return NotFound();
        NewTitle = title?.Trim();
        // Only songs of this playlist, which also keeps the cookie small.
        _picked = Songs.Select(s => s.TrackId).Intersect(tracks ?? []).ToArray();
        if (_picked.Length == 0) Error = T("playlists.pickOne");
        else if (NewTitle is null or "" || NewTitle.Length > PlaylistRules.MaxTitle)
            Error = T("playlists.bad", PlaylistRules.MaxTitle, PlaylistRules.MaxDescription);
        if (Error is not null) return Page();
        if (SignedIn) return await SaveAsync(ct);
        pending.Keep(HttpContext, BasePath, new PendingPost(Action, JsonSerializer.Serialize(new Choice(From, NewTitle!, _picked)), null));
        return Redirect($"{SiteUrls.SignIn(Lang)}?returnUrl={Uri.EscapeDataString(ResumePath)}");
    }

    /// <summary>Back from signing in: saves what the visitor had chosen.</summary>
    public async Task<IActionResult> OnGetResumeAsync(CancellationToken ct)
    {
        if (!SignedIn) return Challenge();
        if (!await LoadAsync(ct)) return NotFound();
        if (pending.Read(HttpContext) is not { Action: Action } post || JsonSerializer.Deserialize<Choice>(post.Value) is not { } choice
            || choice.From != From) return Redirect(SiteUrls.PlaylistCopy(Lang, From));
        (NewTitle, _picked) = (choice.Title, choice.Tracks);
        return await SaveAsync(ct);
    }

    private async Task<IActionResult> SaveAsync(CancellationToken ct)
    {
        if (await current.GetAsync(ct) is not { } me) return Challenge();
        if (me.Status == MemberStatus.Pending)
        {
            // New fans pick a display name first, then come back here.
            pending.Keep(HttpContext, BasePath, new PendingPost(Action, JsonSerializer.Serialize(new Choice(From, NewTitle!, _picked!)), null));
            TempData[SignInModel.ReturnKey] = ResumePath;
            return Redirect(SiteUrls.Join(Lang));
        }
        pending.Forget(HttpContext, BasePath);
        var (id, outcome) = await playlists.CopyAsync(me.MemberId, From, NewTitle, _picked!, time.GetUtcNow(), ct);
        switch (outcome)
        {
            case PlaylistOutcome.Ok:
                TempData["site.flash"] = T("playlists.ready");
                return Redirect(SiteUrls.PlaylistEdit(Lang, id));
            case PlaylistOutcome.NotFound: return NotFound();
            case PlaylistOutcome.NotAllowed: return Forbid();
            case PlaylistOutcome.TooMany: Error = T("playlists.tooMany", PlaylistRules.MaxPlaylists); break;
            default: Error = T("playlists.bad", PlaylistRules.MaxTitle, PlaylistRules.MaxDescription); break;
        }
        return Page();
    }

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        if (await playlists.GetAsync(From, User.MemberId(), ct) is not { } source) return false;
        Source = source;
        Songs = await playlists.TracksAsync(From, ct);
        if (Songs.Count == 0) return false;
        Meta = new PageMeta { Title = T("playlists.invite") + " | Kreyol Music", CanonicalPath = BasePath, NoIndex = true };
        return true;
    }
}
