using KreyolMusic.Core.Routing;
using KreyolMusic.Core.Social;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Community;

/// <summary>/{lang}/community/{id}/{slug}: one thread with its poll, reactions and replies.
/// Inactive threads are shown only to their author and to moderators.</summary>
public sealed class ThreadModel(SocialService social, CurrentFan current, SocialBlockLoader loader, ISocialStore store) : SitePageModel
{
    [BindProperty(SupportsGet = true)] public long Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? Slug { get; set; }
    [BindProperty] public List<string?> PollOptions { get; set; } = [];

    public CommunityThread Thread { get; private set; } = null!;
    public Topic? Topic { get; private set; }
    public SocialBlock Social { get; private set; } = null!;
    public Poll? Poll { get; private set; }
    public string? PollError { get; private set; }

    /// <summary>The author and moderators can add a poll, or change it while nobody has voted.</summary>
    public bool CanEditPoll { get; private set; }

    /// <summary>Saving the poll takes the thread down until it is approved again.</summary>
    public bool PollNeedsReview { get; private set; }
    public string Path { get; private set; } = "";
    public string ShareUrl { get; private set; } = "";

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct)) return NotFound();
        if (!string.Equals(Request.Path.Value, Path, StringComparison.Ordinal))
            return RedirectPermanent(Path + Request.QueryString);
        PollOptions = Poll?.Options.Select(o => (string?)o.Label).ToList() ?? [];
        return Page();
    }

    public async Task<IActionResult> OnPostPollAsync(CancellationToken ct)
    {
        if (User.MemberId() is not { } memberId) return Challenge();
        var outcome = await social.SavePollAsync(memberId, Id, PollOptions, ct);
        if (outcome == SocialOutcome.NotFound || !await LoadAsync(ct)) return NotFound();
        switch (outcome)
        {
            case SocialOutcome.Ok:
                if (!Thread.IsActive) TempData[SocialBlock.FlashKey] = T("social.sentForReview");
                return Redirect(Path);
            case SocialOutcome.BadPoll:
                PollError = T("poll.invalid", Poll.LabelMaxLength);
                return Page();
            case SocialOutcome.PollHasVotes:
                TempData[SocialBlock.FlashKey] = T("poll.voted");
                return Redirect(Path + "#comments");
            default:
                return Forbid();
        }
    }

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        var me = await current.GetAsync(ct);
        var thread = await social.GetVisibleThreadAsync(Id, me, ct);
        if (thread is null) return false;

        Thread = thread;
        var slug = Core.Routing.Slug.From(thread.Title, "thread");
        Path = SiteUrls.Thread(Lang, thread.ThreadId, slug);
        ShareUrl = HttpContext.Origin() + Path;
        if (thread.TopicKey is not null)
            Topic = (await store.ListTopicsAsync(ct)).FirstOrDefault(t => t.Key == thread.TopicKey);
        Poll = (await store.GetPollsAsync([thread.ThreadId], me?.MemberId, ct)).GetValueOrDefault(thread.ThreadId);
        Social = await loader.LoadAsync(Lang, TargetType.Thread, thread.ThreadId, Path, "community.replies.title",
            HttpMethods.IsGet(Request.Method) ? TempData[SocialBlock.FlashKey] as string : null, ct);
        CanEditPoll = Social.Viewer == ViewerState.CanPost && (me!.CanModerate || me.MemberId == thread.MemberId)
            && Poll is not { Votes: > 0 };
        PollNeedsReview = thread.IsActive && me is { CanModerate: false };

        var text = thread.Body.Length > 160 ? thread.Body[..157].TrimEnd() + "…" : thread.Body;
        var picture = thread.IsActive ? ThreadPicture.For(thread, Poll, Topic) : null;
        Meta = new PageMeta
        {
            Title = $"{thread.Title} | {T("community.title")} | Kreyol Music",
            Description = text.ReplaceLineEndings(" "),
            // The thread is written in one language; that version is the one to index.
            CanonicalPath = SiteUrls.Thread(thread.Lang, thread.ThreadId, slug),
            NoIndex = !thread.IsActive,
            ShareUrl = ShareUrl,
            ImageUrl = picture is null ? null : HttpContext.Origin() + SiteUrls.ThreadPicture(thread.ThreadId, picture.Version),
            ImageSize = picture is null ? null : (ThreadPicture.Width, ThreadPicture.Height),
            ImageAlt = picture is null ? null : thread.Title,
        };
        return true;
    }
}
