namespace KreyolMusic.Core.Social;

public interface ISocialStore
{
    /// <summary>Active comments on a target, oldest first, plus the viewer's own inactive ones.</summary>
    Task<IReadOnlyList<Comment>> GetCommentsAsync(string targetType, long targetId, Guid? viewer,
        long afterId = 0, int limit = 200, CancellationToken ct = default);

    Task<Comment> AddCommentAsync(string targetType, long targetId, Guid memberId, string body, DateTimeOffset now,
        CancellationToken ct = default);

    Task<int> CountRecentPostsAsync(Guid memberId, DateTimeOffset since, CancellationToken ct = default);

    Task<ReactionSummary> GetReactionsAsync(string targetType, long targetId, Guid? viewer, CancellationToken ct = default);

    /// <summary>Adds the reaction, or removes it if the fan already had it. Returns true if it is now on.</summary>
    Task<bool> ToggleReactionAsync(string targetType, long targetId, Guid memberId, string emoji, DateTimeOffset now,
        CancellationToken ct = default);

    Task<CommunityThread> AddThreadAsync(Guid memberId, int? siteId, string? topicKey, string lang, string title, string body,
        DateTimeOffset now, CancellationToken ct = default);

    Task<CommunityThread?> GetThreadAsync(long threadId, CancellationToken ct = default);

    /// <summary>Active threads, most recent activity first, plus the viewer's own inactive ones;
    /// optionally for one culture, one topic, or both.</summary>
    Task<IReadOnlyList<CommunityThread>> ListThreadsAsync(Guid? viewer, int? siteId, string? topicKey, int limit, int offset,
        CancellationToken ct = default);

    /// <summary>Every topic in display order, hidden ones included.</summary>
    Task<IReadOnlyList<Topic>> ListTopicsAsync(CancellationToken ct = default);

    Task<IReadOnlyList<ModerationItem>> ListForModerationAsync(string status, int limit, CancellationToken ct = default);

    /// <summary>Sets the status of a comment or thread. False if it doesn't exist.</summary>
    Task<bool> SetStatusAsync(string kind, long id, string status, Guid moderatorId, DateTimeOffset now,
        CancellationToken ct = default);
}
