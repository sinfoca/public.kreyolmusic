using System.Text.Json;
using KreyolMusic.Core.Content;
using KreyolMusic.Core.Data;
using Npgsql;
using NpgsqlTypes;
using static KreyolMusic.Core.Data.DbFunction;

namespace KreyolMusic.Core.Social;

/// <summary>ISocialStore over the fans.fn_public_social_* functions (database/fans/003_functions.sql).
/// Public views only ever expose a fan's display name, never their email.</summary>
public sealed class NpgsqlSocialStore(NpgsqlDataSource db) : ISocialStore
{
    public async Task<IReadOnlyList<Comment>> GetCommentsAsync(string targetType, long targetId, Guid? viewer,
        long afterId = 0, int limit = 200, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_social_comment_list", P("p_target_type", targetType),
            P("p_target_id", targetId), P("p_viewer", NpgsqlDbType.Uuid, viewer), P("p_after_id", afterId), P("p_limit", limit));
        var list = new List<Comment>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(ReadComment(r));
        return list;
    }

    public async Task<Comment> AddCommentAsync(string targetType, long targetId, Guid memberId, string body,
        DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_social_comment_insert", P("p_target_type", targetType),
            P("p_target_id", targetId), P("p_member_id", memberId), P("p_body", body), P("p_now", now));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return ReadComment(r);
    }

    public async Task<int> CountRecentPostsAsync(Guid memberId, DateTimeOffset since, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_social_post_count", P("p_member_id", memberId), P("p_since", since));
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
    }

    public async Task<ReactionSummary> GetReactionsAsync(string targetType, long targetId, Guid? viewer,
        CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_social_reaction_list", P("p_target_type", targetType),
            P("p_target_id", targetId), P("p_viewer", NpgsqlDbType.Uuid, viewer));
        var counts = new Dictionary<string, int>();
        var mine = new HashSet<string>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            counts[r.GetString(0)] = r.GetInt32(1);
            if (r.GetBoolean(2)) mine.Add(r.GetString(0));
        }
        return new ReactionSummary(counts, mine);
    }

    public async Task<bool> ToggleReactionAsync(string targetType, long targetId, Guid memberId, string emoji,
        DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_social_reaction_toggle", P("p_target_type", targetType),
            P("p_target_id", targetId), P("p_member_id", memberId), P("p_emoji", emoji), P("p_now", now));
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<CommunityThread> AddThreadAsync(Guid memberId, int? siteId, string? topicKey, string lang,
        string title, string body, IReadOnlyList<string> pollOptions, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_social_thread_insert", P("p_member_id", memberId),
            P("p_site_id", NpgsqlDbType.Integer, siteId), P("p_topic_key", NpgsqlDbType.Text, topicKey), P("p_lang", lang),
            P("p_title", title), P("p_body", body), P("p_poll_options", pollOptions.ToArray()), P("p_now", now));
        var id = (long)(await cmd.ExecuteScalarAsync(ct))!;
        return (await GetThreadAsync(id, ct))!;
    }

    public async Task<CommunityThread?> GetThreadAsync(long threadId, CancellationToken ct = default) =>
        (await ThreadsAsync(threadId, null, null, null, 1, 0, ct)).FirstOrDefault();

    public Task<IReadOnlyList<CommunityThread>> ListThreadsAsync(Guid? viewer, int? siteId, string? topicKey,
        int limit, int offset, CancellationToken ct = default) => ThreadsAsync(null, viewer, siteId, topicKey, limit, offset, ct);

    private async Task<IReadOnlyList<CommunityThread>> ThreadsAsync(long? threadId, Guid? viewer, int? siteId, string? topicKey,
        int limit, int offset, CancellationToken ct)
    {
        await using var cmd = Call(db, "fans.fn_public_social_thread_list", P("p_thread_id", NpgsqlDbType.Bigint, threadId),
            P("p_viewer", NpgsqlDbType.Uuid, viewer), P("p_site_id", NpgsqlDbType.Integer, siteId),
            P("p_topic_key", NpgsqlDbType.Text, topicKey), P("p_limit", limit), P("p_offset", offset));
        var list = new List<CommunityThread>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(ReadThread(r));
        return list;
    }

    public async Task<IReadOnlyList<Topic>> ListTopicsAsync(CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_social_topic_list");
        var list = new List<Topic>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            list.Add(new Topic(r.GetString(0), JsonSerializer.Deserialize<Dictionary<string, string>>(r.GetString(1))!,
                r.GetInt32(2), r.GetBoolean(3)));
        return list;
    }

    public async Task<IReadOnlyDictionary<long, Poll>> GetPollsAsync(IReadOnlyCollection<long> threadIds, Guid? viewer,
        CancellationToken ct = default)
    {
        var options = new Dictionary<long, List<PollOption>>();
        if (threadIds.Count == 0) return new Dictionary<long, Poll>();
        await using var cmd = Call(db, "fans.fn_public_social_poll_list", P("p_thread_ids", threadIds.ToArray()),
            P("p_viewer", NpgsqlDbType.Uuid, viewer));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            if (!options.TryGetValue(r.GetInt64(0), out var list)) options[r.GetInt64(0)] = list = [];
            list.Add(new PollOption(r.GetInt64(1), r.GetString(2), r.GetInt32(3), r.GetBoolean(4)));
        }
        return options.ToDictionary(o => o.Key, o => new Poll(o.Value));
    }

    public async Task<string> SavePollAsync(long threadId, Guid memberId, IReadOnlyList<string> options, DateTimeOffset now,
        CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_social_poll_save", P("p_thread_id", threadId),
            P("p_member_id", memberId), P("p_options", options.ToArray()), P("p_now", now));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<bool> VoteAsync(long threadId, Guid memberId, long optionId, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_social_poll_vote", P("p_thread_id", threadId),
            P("p_member_id", memberId), P("p_option_id", optionId), P("p_now", now));
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<string> ExportPollsAsync(Guid memberId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_social_poll_export", P("p_member_id", memberId));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<IReadOnlyList<CommunityThread>> RelatedThreadsAsync(long threadId, int limit, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_social_thread_related_list", P("p_thread_id", threadId), P("p_limit", limit));
        var list = new List<CommunityThread>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(ReadThread(r));
        return list;
    }

    public async Task<TrackHit?> RelatedSongAsync(long threadId, CancellationToken ct = default)
    {
        // A few, best first: the database can't tell a video link from a playlist link, which has no player.
        await using var cmd = Call(db, "fans.fn_public_social_thread_song_list", P("p_thread_id", threadId), P("p_limit", 5));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            if (NpgsqlMusicRepository.ReadTrackHit(r) is { Playable: true } hit) return hit;
        return null;
    }

    public async Task<ArticleSummary?> RelatedArticleAsync(long threadId, string lang, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_social_thread_article_list", P("p_thread_id", threadId),
            P("p_lang", lang), P("p_limit", 1));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? NpgsqlContentRepository.ReadSummary(r, lang) : null;
    }

    public async Task<CommunityThread?> GetWeeklyQuestionAsync(CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_social_question_current");
        return await cmd.ExecuteScalarAsync(ct) is long id ? await GetThreadAsync(id, ct) : null;
    }

    public async Task<IReadOnlyList<ModerationItem>> ListForModerationAsync(string status, int limit,
        CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_social_moderation_list", P("p_status", status), P("p_limit", limit));
        return await ReadItemsAsync(cmd, ct);
    }

    /// <summary>Rows of fn_public_social_moderation_list and fn_public_admin_fan_post_list.</summary>
    internal static async Task<IReadOnlyList<ModerationItem>> ReadItemsAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        var list = new List<ModerationItem>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add(new ModerationItem
            {
                Kind = r.GetString(0),
                Id = r.GetInt64(1),
                TargetType = r.GetString(2),
                TargetId = r.GetInt64(3),
                AuthorName = r.GetString(4),
                AuthorEmail = r.GetString(5),
                Title = r.IsDBNull(6) ? null : r.GetString(6),
                Body = r.GetString(7),
                Status = r.GetString(8),
                CreatedAt = r.GetFieldValue<DateTimeOffset>(9),
                AuthorId = r.GetGuid(10),
            });
        }
        return list;
    }

    public async Task<DateTimeOffset?> GetPausedUntilAsync(Guid memberId, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_social_pause_until", P("p_member_id", memberId), P("p_now", now));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) && !r.IsDBNull(0) ? r.GetFieldValue<DateTimeOffset>(0) : null;
    }

    public async Task<bool> SetStatusAsync(string kind, long id, string status, Guid moderatorId, DateTimeOffset now,
        CancellationToken ct = default)
    {
        if (kind is not ("comment" or "thread")) throw new ArgumentOutOfRangeException(nameof(kind));
        await using var cmd = Call(db, "fans.fn_public_social_status_set", P("p_kind", kind), P("p_item_id", id),
            P("p_status", status), P("p_moderator_id", moderatorId), P("p_now", now));
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }

    private static Comment ReadComment(NpgsqlDataReader r) => new()
    {
        CommentId = r.GetInt64(0),
        TargetType = r.GetString(1),
        TargetId = r.GetInt64(2),
        MemberId = r.GetGuid(3),
        AuthorName = r.GetString(4),
        Body = r.GetString(5),
        Status = r.GetString(6),
        CreatedAt = r.GetFieldValue<DateTimeOffset>(7),
    };

    private static CommunityThread ReadThread(NpgsqlDataReader r) => new()
    {
        ThreadId = r.GetInt64(0),
        MemberId = r.GetGuid(1),
        AuthorName = r.GetString(2),
        SiteId = r.IsDBNull(3) ? null : r.GetInt32(3),
        Lang = r.GetString(4),
        Title = r.GetString(5),
        Body = r.GetString(6),
        Status = r.GetString(7),
        CreatedAt = r.GetFieldValue<DateTimeOffset>(8),
        ReplyCount = r.GetInt32(9),
        LastActivityAt = r.GetFieldValue<DateTimeOffset>(10),
        TopicKey = r.IsDBNull(11) ? null : r.GetString(11),
    };
}
