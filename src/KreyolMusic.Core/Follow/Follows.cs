using Npgsql;
using static KreyolMusic.Core.Data.DbFunction;

namespace KreyolMusic.Core.Follow;

public sealed record FollowState(long Followers, bool Following);

/// <summary>An artist a fan follows, for their account page.</summary>
public sealed record FollowedArtist(int ArtistId, string Name, string? ImagePath, DateTimeOffset FollowedAt)
{
    public string Slug => Content.Artists.SlugFor(Name);
}

/// <summary>A culture a fan follows, for their account page.</summary>
public sealed record FollowedCulture(int SiteId, string Name, DateTimeOffset FollowedAt);

public interface IFollowRepository
{
    Task<FollowState> GetCultureStateAsync(Guid? memberId, int siteId, CancellationToken ct = default);

    /// <summary>False when nothing could be done: unknown culture, or a member who is not active.</summary>
    Task<bool> SetCultureAsync(Guid memberId, int siteId, bool follow, DateTimeOffset now, CancellationToken ct = default);

    Task<IReadOnlyList<FollowedCulture>> MyCulturesAsync(Guid memberId, CancellationToken ct = default);

    Task<FollowState> GetStateAsync(Guid? memberId, int artistId, CancellationToken ct = default);

    /// <summary>False when nothing could be done: unknown or hidden artist, or a member who is not active.</summary>
    Task<bool> SetAsync(Guid memberId, int artistId, bool follow, CancellationToken ct = default);

    Task<IReadOnlyList<FollowedArtist>> MineAsync(Guid memberId, CancellationToken ct = default);
}

/// <summary>IFollowRepository over fans.fn_public_follow_* (database/fans/005_follow.sql, and 029_alerts.sql for cultures).</summary>
public sealed class NpgsqlFollowRepository(NpgsqlDataSource db) : IFollowRepository
{
    public async Task<FollowState> GetStateAsync(Guid? memberId, int artistId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_follow_state",
            P("p_member_id", NpgsqlTypes.NpgsqlDbType.Uuid, memberId), P("p_artist_id", artistId));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? new FollowState(r.GetInt64(0), r.GetBoolean(1)) : new FollowState(0, false);
    }

    public async Task<bool> SetAsync(Guid memberId, int artistId, bool follow, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_follow_set",
            P("p_member_id", memberId), P("p_artist_id", artistId), P("p_follow", follow));
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    public async Task<IReadOnlyList<FollowedArtist>> MineAsync(Guid memberId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_follow_mine", P("p_member_id", memberId));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<FollowedArtist>();
        while (await r.ReadAsync(ct))
            list.Add(new FollowedArtist(r.GetInt32(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2),
                r.GetFieldValue<DateTimeOffset>(3)));
        return list;
    }

    public async Task<FollowState> GetCultureStateAsync(Guid? memberId, int siteId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_follow_culture_state",
            P("p_member_id", NpgsqlTypes.NpgsqlDbType.Uuid, memberId), P("p_site_id", siteId));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? new FollowState(r.GetInt64(0), r.GetBoolean(1)) : new FollowState(0, false);
    }

    public async Task<bool> SetCultureAsync(Guid memberId, int siteId, bool follow, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_follow_culture_set",
            P("p_member_id", memberId), P("p_site_id", siteId), P("p_follow", follow), P("p_now", now));
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    public async Task<IReadOnlyList<FollowedCulture>> MyCulturesAsync(Guid memberId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_follow_culture_mine", P("p_member_id", memberId));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<FollowedCulture>();
        while (await r.ReadAsync(ct))
            list.Add(new FollowedCulture(r.GetInt32(0), r.GetString(1), r.GetFieldValue<DateTimeOffset>(2)));
        return list;
    }
}
