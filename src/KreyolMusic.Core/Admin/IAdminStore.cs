using System.Net;

namespace KreyolMusic.Core.Admin;

public interface IAdminStore
{
    Task<AdminUser?> GetAsync(Guid userId, CancellationToken ct = default);
    Task<IReadOnlyList<AdminUser>> ListAsync(CancellationToken ct = default);
    Task<AdminOutcome> SaveAccessAsync(Guid actorId, Guid userId, IReadOnlyList<string> sections, bool isOwner,
        DateTimeOffset now, CancellationToken ct = default);
    Task LogAsync(Guid? userId, string? email, string action, string? detail, IPAddress? ip, DateTimeOffset now,
        CancellationToken ct = default);
    Task<IReadOnlyList<AdminLogEntry>> RecentLogAsync(int limit, CancellationToken ct = default);
    Task<int> CountFailuresAsync(string email, DateTimeOffset since, CancellationToken ct = default);
    Task RecordFailureAsync(string email, IPAddress? ip, DateTimeOffset now, CancellationToken ct = default);
    Task ClearFailuresAsync(string email, CancellationToken ct = default);
    Task<AdminOutcome> SetSocialStatusAsync(Guid actorId, string kind, long id, string status, DateTimeOffset now,
        CancellationToken ct = default);
    /// <summary>Adds a community topic or changes one. Invalid when a new topic's key is already used.</summary>
    Task<AdminOutcome> SaveTopicAsync(Guid actorId, Social.Topic topic, bool isNew, DateTimeOffset now, CancellationToken ct = default);
    /// <summary>Pins a live thread as the question of the week, or unpins it (null). Invalid when the thread isn't live.</summary>
    Task<AdminOutcome> SetWeeklyQuestionAsync(Guid actorId, long? threadId, DateTimeOffset now, CancellationToken ct = default);
    Task<AdminOutcome> SetBusinessStatusAsync(Guid actorId, long storeId, string status, DateTimeOffset now,
        CancellationToken ct = default);
    Task<AdminArticlePage> ArticlesAsync(AdminArticleQuery q, CancellationToken ct = default);
    Task<IReadOnlyDictionary<string, long>> ArticleCountsAsync(CancellationToken ct = default);
    Task<AdminArticleDraft?> ArticleAsync(long newsId, string? lang, CancellationToken ct = default);
    Task<AdminEventPage> EventsAsync(AdminEventQuery q, CancellationToken ct = default);
    Task<IReadOnlyDictionary<string, long>> EventCountsAsync(CancellationToken ct = default);
    Task<EventHealth> EventHealthAsync(DateOnly today, CancellationToken ct = default);
    Task<IReadOnlyList<CultureUpcoming>> EventsByCultureAsync(DateOnly today, int days, CancellationToken ct = default);
    /// <summary>Takes past events still awaiting review offline; the count, or -1 when not allowed.</summary>
    Task<int> OfflineStaleEventsAsync(Guid actorId, DateOnly today, CancellationToken ct = default);
    Task<IReadOnlyList<ShowOption>> ShowOptionsAsync(CancellationToken ct = default);
    Task<AdminEventDraft?> EventAsync(long eventId, string? lang, CancellationToken ct = default);
    /// <summary>Sets where an event takes place, or clears it when null. False when not allowed.</summary>
    Task<bool> SaveEventPlaceAsync(Guid actorId, long eventId, Content.EventPlace? place, DateTimeOffset now, CancellationToken ct = default);
    Task<(long? EventId, AdminOutcome Outcome)> SaveEventAsync(Guid actorId, long? eventId, EventForm form, string? body,
        bool setMedia, string? mediaUrl, DateTimeOffset now, CancellationToken ct = default);
    Task<FanStats> FanStatsAsync(DateTimeOffset now, CancellationToken ct = default);
    Task<IReadOnlyList<DailyStat>> DailyStatsAsync(DateOnly from, DateOnly to, CancellationToken ct = default);
    Task<IReadOnlyList<TopArticle>> TopArticlesAsync(DateOnly since, int limit, CancellationToken ct = default);
    Task<ArticleGaps> ArticleGapsAsync(IReadOnlyList<string> langs, int limit, CancellationToken ct = default);
    Task<IReadOnlyList<UpcomingEvent>> UpcomingEventsAsync(DateOnly today, int days, CancellationToken ct = default);
    Task<(long? NewsId, AdminOutcome Outcome)> SaveArticleAsync(Guid actorId, long? newsId, ArticleForm form, string body,
        bool setMedia, string? mediaPath, DateTimeOffset now, CancellationToken ct = default);
}

/// <summary>Checks an email and password against Supabase Auth, the accounts of the current kreyolmusic.com admin.</summary>
public interface IPasswordAuth
{
    /// <summary>The account when the password is right; null when it is wrong.
    /// Throws when Supabase Auth can't be reached.</summary>
    Task<AuthAccount?> CheckAsync(string email, string password, CancellationToken ct = default);
}
