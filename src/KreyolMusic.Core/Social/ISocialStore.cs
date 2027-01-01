using KreyolMusic.Core.Content;

namespace KreyolMusic.Core.Social;

public interface ISocialStore
{
    /// <summary>Active comments on a target, oldest first, plus the viewer's own inactive ones.</summary>
    Task<IReadOnlyList<Comment>> GetCommentsAsync(string targetType, long targetId, Guid? viewer,
        long afterId = 0, int limit = 200, CancellationToken ct = default);

    /// <summary>Active at once when the fan is trusted and the text is plain (no link, phone number or email address), else waiting.</summary>
    Task<Comment> AddCommentAsync(string targetType, long targetId, Guid memberId, string body, bool plain, DateTimeOffset now,
        CancellationToken ct = default);

    Task<int> CountRecentPostsAsync(Guid memberId, DateTimeOffset since, CancellationToken ct = default);

    Task<ReactionSummary> GetReactionsAsync(string targetType, long targetId, Guid? viewer, CancellationToken ct = default);

    /// <summary>Adds the reaction, or removes it if the fan already had it. Returns true if it is now on.</summary>
    Task<bool> ToggleReactionAsync(string targetType, long targetId, Guid memberId, string emoji, DateTimeOffset now,
        CancellationToken ct = default);

    Task<CommunityThread> AddThreadAsync(Guid memberId, int? siteId, string? topicKey, string lang, string title, string body,
        IReadOnlyList<string> pollOptions, DateTimeOffset now, CancellationToken ct = default);

    Task<CommunityThread?> GetThreadAsync(long threadId, CancellationToken ct = default);

    /// <summary>Active threads, most recent activity first, plus the viewer's own inactive ones;
    /// optionally for one culture, one topic, or both.</summary>
    Task<IReadOnlyList<CommunityThread>> ListThreadsAsync(Guid? viewer, int? siteId, string? topicKey, int limit, int offset,
        CancellationToken ct = default);

    /// <summary>Every topic in display order, hidden ones included.</summary>
    Task<IReadOnlyList<Topic>> ListTopicsAsync(CancellationToken ct = default);

    /// <summary>The polls of these threads, by thread id, with the viewer's own answer. Threads without one are left out.</summary>
    Task<IReadOnlyDictionary<long, Poll>> GetPollsAsync(IReadOnlyCollection<long> threadIds, Guid? viewer, CancellationToken ct = default);

    /// <summary>Adds or replaces a thread's poll: ok, invalid, not_found, not_allowed or voted.</summary>
    Task<string> SavePollAsync(long threadId, Guid memberId, IReadOnlyList<string> options, DateTimeOffset now,
        CancellationToken ct = default);

    /// <summary>Records or changes a fan's answer. False when it isn't one of that thread's answers.</summary>
    Task<bool> VoteAsync(long threadId, Guid memberId, long optionId, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>The fan's votes and the polls they wrote, as JSON, for their data download.</summary>
    Task<string> ExportPollsAsync(Guid memberId, CancellationToken ct = default);

    /// <summary>Other active threads: the same topic first, then the same culture, then the latest activity.</summary>
    Task<IReadOnlyList<CommunityThread>> RelatedThreadsAsync(long threadId, int limit, CancellationToken ct = default);

    /// <summary>A song for a thread: by an artist it names, else from its culture, else any. Null when none can be played.</summary>
    Task<TrackHit?> RelatedSongAsync(long threadId, CancellationToken ct = default);

    /// <summary>An article for a thread: about an artist it names, else the closest one that fits its topic.</summary>
    Task<ArticleSummary?> RelatedArticleAsync(long threadId, string lang, CancellationToken ct = default);

    /// <summary>The thread pinned as the question of the week, or null. Admins pin it (IAdminStore.SetWeeklyQuestionAsync).</summary>
    Task<CommunityThread?> GetWeeklyQuestionAsync(CancellationToken ct = default);

    /// <summary>When the fan's pause ends, or null when they may post.</summary>
    Task<DateTimeOffset?> GetPausedUntilAsync(Guid memberId, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>Waiting (inactive), active or refused comments and threads, newest first.</summary>
    Task<IReadOnlyList<ModerationItem>> ListForModerationAsync(string status, int limit, CancellationToken ct = default);

    /// <summary>Sets the status of a comment or thread. False if it doesn't exist.</summary>
    Task<bool> SetStatusAsync(string kind, long id, string status, Guid moderatorId, DateTimeOffset now,
        CancellationToken ct = default);
}
