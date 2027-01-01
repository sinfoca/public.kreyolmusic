using KreyolMusic.Core.Content;
using KreyolMusic.Core.Routing;
using KreyolMusic.Core.Social;
using KreyolMusic.Core.Translation;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;

namespace KreyolMusic.Web.Pages.Community;

/// <summary>/{lang}/community/{id}/{slug}: one thread with its poll, reactions and replies.
/// Inactive threads are shown only to their author and to moderators.</summary>
public sealed class ThreadModel(SocialService social, CurrentFan current, SocialBlockLoader loader, ISocialStore store,
    SiteRegistry sites, IMemoryCache cache, ITranslationStore translations,
    IFanConnectionStore connections) : SitePageModel
{
    [BindProperty(SupportsGet = true)] public long Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? Slug { get; set; }
    [BindProperty] public List<string?> PollOptions { get; set; } = [];

    public CommunityThread Thread { get; private set; } = null!;
    public Topic? Topic { get; private set; }
    public SocialBlock Social { get; private set; } = null!;
    /// <summary>The author, when their page is open.</summary>
    public IReadOnlySet<Guid> AuthorPage { get; private set; } = new HashSet<Guid>();
    public Poll? Poll { get; private set; }
    public string? PollError { get; private set; }

    /// <summary>The author and moderators can add a poll, or change it while nobody has voted.</summary>
    public bool CanEditPoll { get; private set; }

    /// <summary>Saving the poll takes the thread down until it is approved again.</summary>
    public bool PollNeedsReview { get; private set; }

    /// <summary>This thread is the pinned question of the week.</summary>
    public bool IsWeeklyQuestion { get; private set; }

    /// <summary>What to read next: more threads, a song and an article. Only under threads everyone can see.</summary>
    public IReadOnlyList<CommunityThread> NextThreads { get; private set; } = [];
    public TrackHit? NextSong { get; private set; }
    public ArticleSummary? NextArticle { get; private set; }
    public IReadOnlyList<Site> Sites { get; private set; } = [];
    public IReadOnlyDictionary<string, string> TopicNames { get; private set; } = new Dictionary<string, string>();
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

        Thread = thread = (await translations.InLanguageAsync([thread], Lang, ct))[0];
        var slug = Core.Routing.Slug.From(thread.Title, "thread");
        Path = SiteUrls.Thread(Lang, thread.ThreadId, slug);
        ShareUrl = HttpContext.Origin() + Path;
        var topics = await store.ListTopicsAsync(ct);
        Topic = topics.FirstOrDefault(t => t.Key == thread.TopicKey);
        TopicNames = topics.ToDictionary(t => t.Key, t => t.Name(Lang));
        Poll = await translations.InLanguageAsync(
            (await store.GetPollsAsync([thread.ThreadId], me?.MemberId, ct)).GetValueOrDefault(thread.ThreadId), thread, Lang, ct);
        Social = await loader.LoadAsync(Lang, TargetType.Thread, thread.ThreadId, Path, "community.replies.title",
            HttpMethods.IsGet(Request.Method) ? TempData[SocialBlock.FlashKey] as string : null, ct);
        AuthorPage = await connections.OpenPagesAsync([thread.MemberId], ct);
        CanEditPoll = Social.Viewer == ViewerState.CanPost && (me!.CanModerate || me.MemberId == thread.MemberId)
            && Poll is not { Votes: > 0 } && (me.CanModerate || !thread.IsRefused);
        PollNeedsReview = thread.IsActive && me is { CanModerate: false };

        if (thread.IsActive)
        {
            IsWeeklyQuestion = (await store.GetWeeklyQuestionAsync(ct))?.ThreadId == thread.ThreadId;
            Sites = await sites.AllAsync(ct);
            NextThreads = await translations.InLanguageAsync(await store.RelatedThreadsAsync(thread.ThreadId, 3, ct), Lang, ct);
            // Matching goes through the whole catalog, and its answer rarely changes.
            (NextSong, NextArticle) = await cache.GetOrCreateAsync(("thread-next", thread.ThreadId, Lang), async e =>
            {
                e.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10);
                return (await store.RelatedSongAsync(thread.ThreadId, ct), await store.RelatedArticleAsync(thread.ThreadId, Lang, ct));
            });
        }

        var text = thread.ShownBody.Length > 160 ? thread.ShownBody[..157].TrimEnd() + "…" : thread.ShownBody;
        var picture = thread.IsActive ? ThreadPicture.For(thread, Poll, Topic) : null;
        Meta = new PageMeta
        {
            Title = $"{thread.ShownTitle} | {T("community.title")} | Kreyol Music",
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
