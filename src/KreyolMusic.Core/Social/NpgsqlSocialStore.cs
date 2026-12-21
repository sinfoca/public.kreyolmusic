using Npgsql;
using NpgsqlTypes;

namespace KreyolMusic.Core.Social;

/// <summary>ISocialStore over fans.comment, fans.reaction and fans.thread (database/fans/002_social.sql).
/// Public views only ever expose a fan's display name, never their email.</summary>
public sealed class NpgsqlSocialStore(NpgsqlDataSource db) : ISocialStore
{
    private const string Author = "coalesce(m.display_name, 'Fan')";

    public async Task<IReadOnlyList<Comment>> GetCommentsAsync(string targetType, long targetId, Guid? viewer,
        long afterId = 0, int limit = 200, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"""
            select c.comment_id, c.target_type, c.target_id, c.member_id, {Author}, c.body, c.status, c.created_at
            from fans.comment c
            join fans.member m on m.member_id = c.member_id
            where c.target_type = @t and c.target_id = @id and c.comment_id > @after
              and (c.status = 'active' or c.member_id = @viewer)
            order by c.comment_id
            limit @limit
            """);
        cmd.Parameters.AddWithValue("t", targetType);
        cmd.Parameters.AddWithValue("id", targetId);
        cmd.Parameters.AddWithValue("after", afterId);
        cmd.Parameters.AddWithValue("viewer", NpgsqlDbType.Uuid, (object?)viewer ?? DBNull.Value);
        cmd.Parameters.AddWithValue("limit", limit);
        var list = new List<Comment>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(ReadComment(r));
        return list;
    }

    public async Task<Comment> AddCommentAsync(string targetType, long targetId, Guid memberId, string body,
        DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"""
            with c as (
                insert into fans.comment (target_type, target_id, member_id, body, status, created_at, updated_at)
                values (@t, @id, @m, @b, 'inactive', @now, @now)
                returning *)
            select c.comment_id, c.target_type, c.target_id, c.member_id, {Author}, c.body, c.status, c.created_at
            from c join fans.member m on m.member_id = c.member_id
            """);
        cmd.Parameters.AddWithValue("t", targetType);
        cmd.Parameters.AddWithValue("id", targetId);
        cmd.Parameters.AddWithValue("m", memberId);
        cmd.Parameters.AddWithValue("b", body);
        cmd.Parameters.AddWithValue("now", now);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return ReadComment(r);
    }

    public async Task<int> CountRecentPostsAsync(Guid memberId, DateTimeOffset since, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            select (select count(*) from fans.comment where member_id = @m and created_at >= @since)
                 + (select count(*) from fans.thread where member_id = @m and created_at >= @since)
            """);
        cmd.Parameters.AddWithValue("m", memberId);
        cmd.Parameters.AddWithValue("since", since);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
    }

    public async Task<ReactionSummary> GetReactionsAsync(string targetType, long targetId, Guid? viewer,
        CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            select emoji, count(*)::int, coalesce(bool_or(member_id = @viewer), false)
            from fans.reaction
            where target_type = @t and target_id = @id
            group by emoji
            """);
        cmd.Parameters.AddWithValue("t", targetType);
        cmd.Parameters.AddWithValue("id", targetId);
        cmd.Parameters.AddWithValue("viewer", NpgsqlDbType.Uuid, (object?)viewer ?? DBNull.Value);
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
        // Delete if present; otherwise insert. One statement, so a double click can't create two rows.
        await using var cmd = db.CreateCommand("""
            with d as (
                delete from fans.reaction
                where target_type = @t and target_id = @id and member_id = @m and emoji = @e
                returning 1),
            i as (
                insert into fans.reaction (target_type, target_id, member_id, emoji, created_at)
                select @t, @id, @m, @e, @now where not exists (select 1 from d)
                on conflict do nothing
                returning 1)
            select exists (select 1 from i)
            """);
        cmd.Parameters.AddWithValue("t", targetType);
        cmd.Parameters.AddWithValue("id", targetId);
        cmd.Parameters.AddWithValue("m", memberId);
        cmd.Parameters.AddWithValue("e", emoji);
        cmd.Parameters.AddWithValue("now", now);
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<CommunityThread> AddThreadAsync(Guid memberId, int? siteId, string lang, string title,
        string body, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            insert into fans.thread (member_id, site_id, lang, title, body, status, created_at, updated_at)
            values (@m, @s, @l, @title, @b, 'inactive', @now, @now)
            returning thread_id
            """);
        cmd.Parameters.AddWithValue("m", memberId);
        cmd.Parameters.AddWithValue("s", NpgsqlDbType.Integer, (object?)siteId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("l", lang);
        cmd.Parameters.AddWithValue("title", title);
        cmd.Parameters.AddWithValue("b", body);
        cmd.Parameters.AddWithValue("now", now);
        var id = (long)(await cmd.ExecuteScalarAsync(ct))!;
        return (await GetThreadAsync(id, ct))!;
    }

    private const string ThreadSelect = $"""
        select t.thread_id, t.member_id, {Author}, t.site_id, t.lang, t.title, t.body, t.status, t.created_at,
               coalesce(c.n, 0)::int, greatest(t.created_at, coalesce(c.last_at, t.created_at))
        from fans.thread t
        join fans.member m on m.member_id = t.member_id
        left join lateral (
            select count(*) as n, max(created_at) as last_at
            from fans.comment c
            where c.target_type = 'thread' and c.target_id = t.thread_id and c.status = 'active') c on true
        """;

    public async Task<CommunityThread?> GetThreadAsync(long threadId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand(ThreadSelect + " where t.thread_id = @id");
        cmd.Parameters.AddWithValue("id", threadId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? ReadThread(r) : null;
    }

    public async Task<IReadOnlyList<CommunityThread>> ListThreadsAsync(Guid? viewer, int? siteId, int limit,
        int offset, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand(ThreadSelect + """
             where (t.status = 'active' or t.member_id = @viewer)
               and (@site::int is null or t.site_id = @site)
             order by 11 desc, t.thread_id desc
             limit @limit offset @offset
            """);
        cmd.Parameters.AddWithValue("viewer", NpgsqlDbType.Uuid, (object?)viewer ?? DBNull.Value);
        cmd.Parameters.AddWithValue("site", NpgsqlDbType.Integer, (object?)siteId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("limit", limit);
        cmd.Parameters.AddWithValue("offset", offset);
        var list = new List<CommunityThread>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(ReadThread(r));
        return list;
    }

    public async Task<IReadOnlyList<ModerationItem>> ListForModerationAsync(string status, int limit,
        CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"""
            select * from (
                select 'comment' as kind, c.comment_id as id, c.target_type, c.target_id, {Author} as author,
                       m.email, null::text as title, c.body, c.status, c.created_at
                from fans.comment c join fans.member m on m.member_id = c.member_id
                where c.status = @s
                union all
                select 'thread', t.thread_id, 'thread', t.thread_id, {Author}, m.email, t.title, t.body, t.status, t.created_at
                from fans.thread t join fans.member m on m.member_id = t.member_id
                where t.status = @s
            ) x
            order by created_at desc, id desc
            limit @limit
            """);
        cmd.Parameters.AddWithValue("s", status);
        cmd.Parameters.AddWithValue("limit", limit);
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
            });
        }
        return list;
    }

    public async Task<bool> SetStatusAsync(string kind, long id, string status, Guid moderatorId, DateTimeOffset now,
        CancellationToken ct = default)
    {
        var (table, key) = kind switch
        {
            "comment" => ("fans.comment", "comment_id"),
            "thread" => ("fans.thread", "thread_id"),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        await using var cmd = db.CreateCommand($"""
            update {table} set status = @s, moderated_by = @mod, moderated_at = @now, updated_at = @now
            where {key} = @id
            """);
        cmd.Parameters.AddWithValue("s", status);
        cmd.Parameters.AddWithValue("mod", moderatorId);
        cmd.Parameters.AddWithValue("now", now);
        cmd.Parameters.AddWithValue("id", id);
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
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
    };
}
