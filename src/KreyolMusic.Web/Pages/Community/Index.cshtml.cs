using KreyolMusic.Core.Content;
using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Routing;
using KreyolMusic.Core.Social;
using KreyolMusic.Core.Translation;
using KreyolMusic.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreyolMusic.Web.Pages.Community;

/// <summary>/{lang}/community: the fans' social page. Anyone can read active threads; signed-in
/// fans can start one, in one topic. ?topic= and ?culture= narrow the list, together or apart. New threads stay inactive until a moderator activates them.</summary>
public sealed class IndexModel(ISocialStore store, SocialService social, CurrentFan current, SiteRegistry sites,
    ITranslationStore translations, IFanConnectionStore connections)
    : SitePageModel
{
    public const int PageSize = 30;

    [BindProperty(SupportsGet = true, Name = "topic")] public string? TopicFilter { get; set; }
    [BindProperty(SupportsGet = true, Name = "culture")] public int? CultureFilter { get; set; }
    [BindProperty] public string? TopicKey { get; set; }
    [BindProperty] public string? Title { get; set; }
    [BindProperty] public string? Body { get; set; }
    [BindProperty] public int? SiteId { get; set; }
    [BindProperty] public List<string?> PollOptions { get; set; } = [];

    public int PageNumber { get; private set; } = 1;
    public IReadOnlyList<CommunityThread> Threads { get; private set; } = [];
    public IReadOnlyList<Site> Sites { get; private set; } = [];
    /// <summary>The topics on offer, in the admins' order.</summary>
    public IReadOnlyList<Topic> Topics { get; private set; } = [];
    public IReadOnlyDictionary<string, string> TopicNames { get; private set; } = new Dictionary<string, string>();
    /// <summary>The polls of the listed threads, by thread id.</summary>
    public IReadOnlyDictionary<long, Poll> Polls { get; private set; } = new Dictionary<long, Poll>();
    /// <summary>The pinned question of the week: on the first page of the unfiltered list only.</summary>
    public CommunityThread? Question { get; private set; }
    /// <summary>The authors whose names link to their page.</summary>
    public IReadOnlySet<Guid> OpenPages { get; private set; } = new HashSet<Guid>();
    public Member? Me { get; private set; }
    /// <summary>While an admin's pause on the viewer's posting lasts.</summary>
    public DateTimeOffset? PausedUntil { get; private set; }
    public bool HasMore { get; private set; }
    public string? Error { get; private set; }
    public string? Flash { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        await LoadAsync(ct);
        Flash = TempData[SocialBlock.FlashKey] as string;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (User.MemberId() is not { } memberId) return Challenge();
        var siteId = SiteId is > 0 && await sites.FindAsync(SiteId.Value, ct) is not null ? SiteId : null;
        var result = await social.StartThreadAsync(memberId, Title, Body, Lang, siteId, TopicKey, PollOptions, ct);
        if (result.Ok)
        {
            TempData[SocialBlock.FlashKey] = T("social.sentForReview");
            TempData[FanBell.PostedKey] = "1";
            var t = result.Value!;
            return Redirect(SiteUrls.Thread(Lang, t.ThreadId, Slug.From(t.Title, "thread")));
        }
        Error = result.Outcome switch
        {
            SocialOutcome.Invalid => T("community.titleInvalid"),
            SocialOutcome.NoTopic => T("community.topicInvalid"),
            SocialOutcome.BadPoll => T("poll.invalid", Poll.LabelMaxLength),
            SocialOutcome.TooMany => T("social.tooMany"),
            SocialOutcome.Suspended => T("social.suspended"),
            _ => T("social.completeProfile"),
        };
        await LoadAsync(ct);
        return Page();
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        // Read from the query itself: "page" is also Razor Pages' own route value, which binding would pick first.
        PageNumber = int.TryParse(Request.Query["page"], out var page) ? Math.Clamp(page, 1, 1000) : 1;
        Me = await current.GetAsync(ct);
        if (Me?.Status == MemberStatus.Active) PausedUntil = await social.PausedUntilAsync(Me.MemberId, ct);
        Sites = await sites.AllAsync(ct);
        var topics = await store.ListTopicsAsync(ct);
        Topics = topics.Where(t => t.IsActive).ToList();
        TopicNames = topics.ToDictionary(t => t.Key, t => t.Name(Lang));
        // An unknown topic or culture in the address shows everything.
        if (Topics.All(t => t.Key != TopicFilter)) TopicFilter = null;
        if (Sites.All(s => s.SiteId != CultureFilter)) CultureFilter = null;
        // Someone starting a thread from a filtered list most likely means that topic and culture.
        if (HttpMethods.IsGet(Request.Method)) (TopicKey, SiteId) = (TopicFilter, CultureFilter);
        var rows = await store.ListThreadsAsync(Me?.MemberId, CultureFilter, TopicFilter, PageSize + 1, (PageNumber - 1) * PageSize, ct);
        HasMore = rows.Count > PageSize;
        Threads = rows.Take(PageSize).ToList();
        if (PageNumber == 1 && TopicFilter is null && CultureFilter is null) Question = await store.GetWeeklyQuestionAsync(ct);
        // It stands at the top, so the list doesn't show it again.
        if (Question is { } q) Threads = Threads.Where(t => t.ThreadId != q.ThreadId).ToList();
        Threads = await translations.InLanguageAsync(Threads, Lang, ct);
        if (Question is not null) Question = (await translations.InLanguageAsync([Question], Lang, ct))[0];
        Polls = await store.GetPollsAsync(Threads.Select(t => t.ThreadId).Append(Question?.ThreadId ?? 0).ToList(), Me?.MemberId, ct);
        OpenPages = await connections.OpenPagesAsync(Threads.Select(t => t.MemberId), ct);
        var about = string.Join(" · ", new[] { TopicFilter is null ? null : TopicNames[TopicFilter],
            Sites.FirstOrDefault(s => s.SiteId == CultureFilter)?.Name }.OfType<string>());
        var meta = new PageMeta
        {
            Title = (about.Length > 0 ? about + " | " : "") + T("community.title") + " | Kreyol Music",
            Description = T("community.lead"),
            CanonicalPath = SiteUrls.Community(Lang, TopicFilter, CultureFilter, PageNumber),
        };
        AddLanguageAlternates(meta, l => SiteUrls.Community(l, TopicFilter, CultureFilter));
        Meta = meta;
    }
}
