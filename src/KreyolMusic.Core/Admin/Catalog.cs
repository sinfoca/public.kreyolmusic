using System.Net;
using Npgsql;
using NpgsqlTypes;
using static KreyolMusic.Core.Data.DbFunction;

namespace KreyolMusic.Core.Admin;

/// <summary>Catalog statuses as stored (ac, pe, in, re) and the actions that set them.</summary>
public static class CatalogStatus
{
    public const string Live = "ac", Pending = "pe", Inactive = "in", Removed = "re";

    public static bool IsValidArtist(string? s) => s is Live or Pending or Inactive or Removed;
    public static bool IsValidRelease(string? s) => s is Live or Pending or Removed;

    public static string Label(string s) => s switch
    {
        Live => "Live", Pending => "Pending", Inactive => "Inactive", Removed => "Removed", _ => s,
    };
}

public static class ReleaseTypes
{
    public static readonly IReadOnlyList<string> All = ["album", "book", "other"];
    public static bool IsValid(string? t) => t is not null && All.Contains(t);
    public static string Label(string t) => t switch { "album" => "Album", "book" => "Book", _ => "Other" };
}

/// <summary>Dashboard flags that pick artists or releases needing attention; each one is a list filter.</summary>
public static class CatalogFlags
{
    public const string NoPhoto = "no_photo", NoBio = "no_bio", NoTracks = "no_tracks", NoLinks = "no_links";
    public const string Featured = "featured", NoCover = "no_cover", Uncredited = "uncredited";
    public static readonly IReadOnlyList<string> Artist = [NoPhoto, NoBio, NoTracks, NoLinks];
    public static readonly IReadOnlyList<string> Release = [Featured, NoCover, NoTracks, Uncredited, NoLinks];

    public static string ArtistLabel(string f) => f switch
    {
        NoPhoto => "No photo", NoBio => "No biography", NoTracks => "Not credited on any track", NoLinks => "No social or streaming links",
        _ => f,
    };

    public static string ReleaseLabel(string f) => f switch
    {
        Featured => "Featured now", NoCover => "No cover", NoTracks => "No tracks", Uncredited => "Tracks without an artist",
        NoLinks => "Tracks without a listening link", _ => f,
    };
}

public sealed record AdminArtistQuery(string? State = null, int? SiteId = null, long? RoleId = null, string? Search = null,
    string? Flag = null, int Page = 1, int PageSize = 30);

public sealed record AdminArtist(int ArtistId, int SiteId, string SiteName, string Name, string? ImageUrl, string? Role,
    string State, string? Position, long TrackCount, long ReleaseCount, IReadOnlyList<string> BioLangs, int LinkCount);

public sealed record AdminPage<T>(IReadOnlyList<T> Items, long Total, int Page, int PageSize)
{
    public int PageCount => (int)Math.Max(1, (Total + PageSize - 1) / PageSize);
}

public sealed record AdminArtistRole(long RoleId, string Title, bool IsStaff);

public sealed record ArtistOption(int ArtistId, string Name);

public sealed record AdminArtistDraft(int ArtistId, int SiteId, string Name, string? ImageUrl, long? RoleId, string State,
    string Status, string? Position, bool IsSolo, bool Collaborating, string? ActionUrl, string? SpotifyUrl, string? YoutubeUrl,
    string? ApplePodcastUrl, string? InstagramUrl, string? FacebookUrl, string? TiktokUrl, string? XUrl, string? WebsiteUrl,
    string? Lang, string? Bio, string? OriginalLang, IReadOnlyList<string> Langs, string? LegacyBio, long TrackCount);

/// <summary>What the artist editor saves.</summary>
public sealed record ArtistForm
{
    public int SiteId { get; init; }
    public string? Name { get; init; }
    public long? RoleId { get; init; }
    public string Status { get; init; } = CatalogStatus.Live;
    public string? Position { get; init; }
    public bool IsSolo { get; init; }
    public bool Collaborating { get; init; }
    public string Lang { get; init; } = "en";
    public string? Bio { get; init; }
    public bool RefreshTranslations { get; init; }
    public string? ActionUrl { get; init; }
    public string? SpotifyUrl { get; init; }
    public string? YoutubeUrl { get; init; }
    public string? ApplePodcastUrl { get; init; }
    public string? InstagramUrl { get; init; }
    public string? FacebookUrl { get; init; }
    public string? TiktokUrl { get; init; }
    public string? XUrl { get; init; }
    public string? WebsiteUrl { get; init; }
    public bool RemoveImage { get; init; }
    public byte[]? Image { get; init; }

    public IEnumerable<string?> Links => [ActionUrl, SpotifyUrl, YoutubeUrl, ApplePodcastUrl, InstagramUrl, FacebookUrl, TiktokUrl, XUrl, WebsiteUrl];
}

public sealed record AdminReleaseQuery(string? State = null, int? LabelId = null, string? Search = null, string? Flag = null,
    DateOnly? Today = null, int Page = 1, int PageSize = 25);

public sealed record AdminRelease(long ReleaseId, string Title, string Type, int? LabelId, string? LabelName, DateOnly? Date,
    string State, string? CoverUrl, bool Featured, DateOnly? FeaturingStart, DateOnly? FeaturingEnd, long TrackCount,
    long UncreditedCount, string? Artists);

public sealed record LabelOption(int LabelId, string Name, long ReleaseCount);

public sealed record AdminReleaseDraft(long ReleaseId, string Title, string Type, int? LabelId, DateOnly? Date, string? Description,
    string? CoverUrl, string? ListenUrl, string State, DateOnly? FeaturingStart, DateOnly? FeaturingEnd);

public sealed record TrackCredit(int ArtistId, string Name, bool Featured);

public sealed record AdminTrack(int TrackId, string Title, int? DurationSeconds, string? Url, string State, IReadOnlyList<TrackCredit> Credits)
{
    public string Duration => DurationSeconds is { } s ? $"{s / 60}:{s % 60:00}" : "";
}

/// <summary>What the release editor saves. The release is featured on the site between the two featuring dates.</summary>
public sealed record ReleaseForm
{
    public int? LabelId { get; init; }
    public string? Title { get; init; }
    public string Type { get; init; } = "album";
    public DateOnly? Date { get; init; }
    public string? Description { get; init; }
    public string? ListenUrl { get; init; }
    public string Status { get; init; } = CatalogStatus.Pending;
    public DateOnly? FeaturingStart { get; init; }
    public DateOnly? FeaturingEnd { get; init; }
    public bool RemoveCover { get; init; }
    public byte[]? Cover { get; init; }
}

public sealed record TrackForm
{
    public string? Title { get; init; }
    public string? Duration { get; init; }
    public string? Url { get; init; }
    public string Status { get; init; } = CatalogStatus.Live;
}

public sealed record CatalogHealth(long ReleasesPending, long ReleasesLive, long FeaturedNow, long ReleasesNoCover,
    long ReleasesNoTracks, long TracksUncredited, long TracksNoLink, long ArtistsLive, long ArtistsPending,
    long ArtistsNoPhoto, long ArtistsNoBio, long ArtistsNoTracks);

/// <summary>Reads and writes artists, releases, tracks and credits through fans.fn_public_admin_* (database/fans/018_admin_music.sql).</summary>
public interface ICatalogAdminStore
{
    Task<AdminPage<AdminArtist>> ArtistsAsync(AdminArtistQuery q, CancellationToken ct = default);
    Task<IReadOnlyDictionary<string, long>> ArtistCountsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<AdminArtistRole>> ArtistRolesAsync(CancellationToken ct = default);
    Task<IReadOnlyList<ArtistOption>> ArtistOptionsAsync(CancellationToken ct = default);
    Task<AdminArtistDraft?> ArtistAsync(int artistId, string? lang, CancellationToken ct = default);
    Task<(int? ArtistId, AdminOutcome Outcome)> SaveArtistAsync(Guid actorId, int? artistId, ArtistForm form, string? bio,
        bool setMedia, string? imageUrl, DateTimeOffset now, CancellationToken ct = default);

    Task<AdminPage<AdminRelease>> ReleasesAsync(AdminReleaseQuery q, CancellationToken ct = default);
    Task<IReadOnlyDictionary<string, long>> ReleaseCountsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<LabelOption>> LabelsAsync(CancellationToken ct = default);
    Task<AdminReleaseDraft?> ReleaseAsync(long releaseId, CancellationToken ct = default);
    Task<IReadOnlyList<AdminTrack>> TracksAsync(long releaseId, CancellationToken ct = default);
    Task<(long? ReleaseId, AdminOutcome Outcome)> SaveReleaseAsync(Guid actorId, long? releaseId, ReleaseForm form,
        bool setCover, string? coverUrl, DateTimeOffset now, CancellationToken ct = default);
    Task<(int? TrackId, AdminOutcome Outcome)> SaveTrackAsync(Guid actorId, long releaseId, int? trackId, string title,
        int? seconds, string? url, string status, DateTimeOffset now, CancellationToken ct = default);
    Task<AdminOutcome> CreditAsync(Guid actorId, int trackId, int artistId, string action, DateTimeOffset now, CancellationToken ct = default);

    Task<CatalogHealth> HealthAsync(DateOnly today, CancellationToken ct = default);
}

public sealed class NpgsqlCatalogAdminStore(NpgsqlDataSource db) : ICatalogAdminStore
{
    public async Task<AdminPage<AdminArtist>> ArtistsAsync(AdminArtistQuery q, CancellationToken ct = default)
    {
        var page = Math.Max(1, q.Page);
        await using var cmd = Call(db, "fans.fn_public_admin_artist_list",
            P("p_state", NpgsqlDbType.Text, q.State), P("p_site_id", NpgsqlDbType.Integer, q.SiteId),
            P("p_role_id", NpgsqlDbType.Bigint, q.RoleId), P("p_pattern", NpgsqlDbType.Text, Like(q.Search)),
            P("p_flag", NpgsqlDbType.Text, q.Flag), P("p_limit", q.PageSize), P("p_offset", (page - 1) * q.PageSize));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var items = new List<AdminArtist>();
        long total = 0;
        while (await r.ReadAsync(ct))
        {
            items.Add(new AdminArtist(r.GetInt32(0), r.GetInt32(1), r.GetString(2), r.GetString(3), Str(r, 4), Str(r, 5),
                r.GetString(6), Str(r, 7), r.GetInt64(8), r.GetInt64(9), r.GetFieldValue<string[]>(10), r.GetInt32(11)));
            total = r.GetInt64(12);
        }
        if (items.Count == 0 && page > 1) total = (await ArtistsAsync(q with { Page = 1, PageSize = 1 }, ct)).Total;
        return new AdminPage<AdminArtist>(items, total, page, q.PageSize);
    }

    public Task<IReadOnlyDictionary<string, long>> ArtistCountsAsync(CancellationToken ct = default) =>
        CountsAsync("fans.fn_public_admin_artist_counts", ct);

    public async Task<IReadOnlyList<AdminArtistRole>> ArtistRolesAsync(CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_artist_roles");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<AdminArtistRole>();
        while (await r.ReadAsync(ct)) list.Add(new AdminArtistRole(r.GetInt64(0), r.GetString(1).Trim(), r.GetBoolean(2)));
        return list;
    }

    public async Task<IReadOnlyList<ArtistOption>> ArtistOptionsAsync(CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_artist_options");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<ArtistOption>();
        while (await r.ReadAsync(ct)) list.Add(new ArtistOption(r.GetInt32(0), r.GetString(1)));
        return list;
    }

    public async Task<AdminArtistDraft?> ArtistAsync(int artistId, string? lang, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_artist_item", P("p_artist_id", artistId), P("p_lang", NpgsqlDbType.Text, lang));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        return new AdminArtistDraft(r.GetInt32(0), r.GetInt32(1), r.GetString(2), Str(r, 3), r.IsDBNull(4) ? null : r.GetInt64(4),
            r.GetString(5), r.GetString(6), Str(r, 7), r.GetBoolean(8), r.GetBoolean(9), Str(r, 10), Str(r, 11), Str(r, 12),
            Str(r, 13), Str(r, 14), Str(r, 15), Str(r, 16), Str(r, 17), Str(r, 18), Str(r, 19), Str(r, 20), Str(r, 21),
            r.GetFieldValue<string[]>(22), Str(r, 23), r.GetInt64(24));
    }

    public async Task<(int? ArtistId, AdminOutcome Outcome)> SaveArtistAsync(Guid actorId, int? artistId, ArtistForm f, string? bio,
        bool setMedia, string? imageUrl, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_artist_save",
            P("p_actor_id", actorId), P("p_artist_id", NpgsqlDbType.Integer, artistId), P("p_site_id", f.SiteId),
            P("p_name", NpgsqlDbType.Text, f.Name), P("p_role_id", NpgsqlDbType.Bigint, f.RoleId), P("p_status", f.Status),
            P("p_position", NpgsqlDbType.Text, f.Position), P("p_is_solo", f.IsSolo), P("p_collaborating", f.Collaborating),
            P("p_lang", f.Lang), P("p_bio", NpgsqlDbType.Text, bio), P("p_refresh_translations", f.RefreshTranslations),
            P("p_action_url", NpgsqlDbType.Text, f.ActionUrl), P("p_spotify_url", NpgsqlDbType.Text, f.SpotifyUrl),
            P("p_youtube_url", NpgsqlDbType.Text, f.YoutubeUrl), P("p_applepodcast_url", NpgsqlDbType.Text, f.ApplePodcastUrl),
            P("p_instagram_url", NpgsqlDbType.Text, f.InstagramUrl), P("p_facebook_url", NpgsqlDbType.Text, f.FacebookUrl),
            P("p_tiktok_url", NpgsqlDbType.Text, f.TiktokUrl), P("p_x_url", NpgsqlDbType.Text, f.XUrl),
            P("p_website_url", NpgsqlDbType.Text, f.WebsiteUrl), P("p_set_media", setMedia),
            P("p_img_url", NpgsqlDbType.Text, imageUrl), P("p_now", now));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return (r.IsDBNull(0) ? null : r.GetInt32(0), Outcome(r.GetString(1)));
    }

    public async Task<AdminPage<AdminRelease>> ReleasesAsync(AdminReleaseQuery q, CancellationToken ct = default)
    {
        var page = Math.Max(1, q.Page);
        await using var cmd = Call(db, "fans.fn_public_admin_release_list",
            P("p_state", NpgsqlDbType.Text, q.State), P("p_label_id", NpgsqlDbType.Integer, q.LabelId),
            P("p_pattern", NpgsqlDbType.Text, Like(q.Search)), P("p_flag", NpgsqlDbType.Text, q.Flag),
            P("p_today", q.Today ?? DateOnly.FromDateTime(DateTime.UtcNow)), P("p_limit", q.PageSize), P("p_offset", (page - 1) * q.PageSize));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var items = new List<AdminRelease>();
        long total = 0;
        while (await r.ReadAsync(ct))
        {
            items.Add(new AdminRelease(r.GetInt64(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetInt32(3), Str(r, 4),
                Date(r, 5), r.GetString(6), Str(r, 7), r.GetBoolean(8), Date(r, 9), Date(r, 10), r.GetInt64(11), r.GetInt64(12), Str(r, 13)));
            total = r.GetInt64(14);
        }
        if (items.Count == 0 && page > 1) total = (await ReleasesAsync(q with { Page = 1, PageSize = 1 }, ct)).Total;
        return new AdminPage<AdminRelease>(items, total, page, q.PageSize);
    }

    public Task<IReadOnlyDictionary<string, long>> ReleaseCountsAsync(CancellationToken ct = default) =>
        CountsAsync("fans.fn_public_admin_release_counts", ct);

    public async Task<IReadOnlyList<LabelOption>> LabelsAsync(CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_label_options");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<LabelOption>();
        while (await r.ReadAsync(ct)) list.Add(new LabelOption(r.GetInt32(0), r.GetString(1), r.GetInt64(2)));
        return list;
    }

    public async Task<AdminReleaseDraft?> ReleaseAsync(long releaseId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_release_item", P("p_release_id", releaseId));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        return new AdminReleaseDraft(r.GetInt64(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetInt32(3), Date(r, 4),
            Str(r, 5), Str(r, 6), Str(r, 7), r.GetString(8), Date(r, 9), Date(r, 10));
    }

    public async Task<IReadOnlyList<AdminTrack>> TracksAsync(long releaseId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_release_tracks", P("p_release_id", releaseId));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<AdminTrack>();
        while (await r.ReadAsync(ct))
        {
            var ids = r.GetFieldValue<int[]>(5);
            var names = r.GetFieldValue<string[]>(6);
            var featured = r.GetFieldValue<bool[]>(7);
            list.Add(new AdminTrack(r.GetInt32(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetInt32(2), Str(r, 3), r.GetString(4),
                ids.Select((id, i) => new TrackCredit(id, names[i], featured[i])).ToList()));
        }
        return list;
    }

    public async Task<(long? ReleaseId, AdminOutcome Outcome)> SaveReleaseAsync(Guid actorId, long? releaseId, ReleaseForm f,
        bool setCover, string? coverUrl, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_release_save",
            P("p_actor_id", actorId), P("p_release_id", NpgsqlDbType.Bigint, releaseId), P("p_label_id", NpgsqlDbType.Integer, f.LabelId),
            P("p_title", NpgsqlDbType.Text, f.Title), P("p_type", f.Type), P("p_date", NpgsqlDbType.Date, f.Date),
            P("p_description", NpgsqlDbType.Text, f.Description), P("p_listen_url", NpgsqlDbType.Text, f.ListenUrl),
            P("p_status", f.Status), P("p_featuring_start", NpgsqlDbType.Date, f.FeaturingStart),
            P("p_featuring_end", NpgsqlDbType.Date, f.FeaturingEnd), P("p_set_cover", setCover),
            P("p_cover_url", NpgsqlDbType.Text, coverUrl), P("p_now", now));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return (r.IsDBNull(0) ? null : r.GetInt64(0), Outcome(r.GetString(1)));
    }

    public async Task<(int? TrackId, AdminOutcome Outcome)> SaveTrackAsync(Guid actorId, long releaseId, int? trackId, string title,
        int? seconds, string? url, string status, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_track_save",
            P("p_actor_id", actorId), P("p_release_id", releaseId), P("p_track_id", NpgsqlDbType.Integer, trackId),
            P("p_title", title), P("p_duration_seconds", NpgsqlDbType.Integer, seconds), P("p_url", NpgsqlDbType.Text, url),
            P("p_status", status), P("p_now", now));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return (r.IsDBNull(0) ? null : r.GetInt32(0), Outcome(r.GetString(1)));
    }

    public async Task<AdminOutcome> CreditAsync(Guid actorId, int trackId, int artistId, string action, DateTimeOffset now,
        CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_track_credit", P("p_actor_id", actorId), P("p_track_id", trackId),
            P("p_artist_id", artistId), P("p_action", action), P("p_now", now));
        return Outcome(await cmd.ExecuteScalarAsync(ct) as string);
    }

    public async Task<CatalogHealth> HealthAsync(DateOnly today, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_catalog_health", P("p_today", today));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return new CatalogHealth(r.GetInt64(0), r.GetInt64(1), r.GetInt64(2), r.GetInt64(3), r.GetInt64(4), r.GetInt64(5),
            r.GetInt64(6), r.GetInt64(7), r.GetInt64(8), r.GetInt64(9), r.GetInt64(10), r.GetInt64(11));
    }

    private async Task<IReadOnlyDictionary<string, long>> CountsAsync(string function, CancellationToken ct)
    {
        await using var cmd = Call(db, function);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var counts = new Dictionary<string, long>();
        while (await r.ReadAsync(ct)) counts[r.GetString(0)] = r.GetInt64(1);
        return counts;
    }

    private static string? Like(string? text) => string.IsNullOrWhiteSpace(text) ? null :
        "%" + text.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";

    private static string? Str(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
    private static DateOnly? Date(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetFieldValue<DateOnly>(i);

    private static AdminOutcome Outcome(string? s) => s switch
    {
        "ok" => AdminOutcome.Ok, "not_allowed" => AdminOutcome.NotAllowed, "not_found" => AdminOutcome.NotFound, _ => AdminOutcome.Invalid,
    };
}

/// <summary>Artist and catalog edits from the admin portal: checks them, uploads images, writes them and logs them.</summary>
public sealed class CatalogAdminService(ICatalogAdminStore store, IAdminStore admins, IArticleImageStore images, ArticleHtml html,
    TimeProvider time)
{
    public async Task<(int? ArtistId, AdminOutcome Outcome, string? Problem)> SaveArtistAsync(AdminUser admin, int? artistId,
        ArtistForm form, IPAddress? ip, CancellationToken ct = default)
    {
        if (!admin.Can(AdminSections.Artists)) return (null, AdminOutcome.NotAllowed, null);
        var problem =
            string.IsNullOrWhiteSpace(form.Name) ? "Add the artist's name." :
            form.Name.Trim().Length > 150 ? "The name is too long (150 characters at most)." :
            form.RoleId is null ? "Choose a role." :
            !CatalogStatus.IsValidArtist(form.Status) ? "Choose a status." :
            form.Position?.Length > 200 ? "The position is too long (200 characters at most)." :
            form.Links.Any(BadUrl) ? "Links must start with https:// or http://." : null;
        if (problem is not null) return (null, AdminOutcome.Invalid, problem);
        var (setMedia, url, imageProblem) = await UploadAsync(form.Image, form.RemoveImage, "artists", ct);
        if (imageProblem is not null) return (null, AdminOutcome.Invalid, imageProblem);
        var now = time.GetUtcNow();
        var (id, outcome) = await store.SaveArtistAsync(admin.UserId, artistId, form, html.Clean(form.Bio), setMedia, url, now, ct);
        if (outcome == AdminOutcome.Ok)
            await admins.LogAsync(admin.UserId, admin.Email, artistId is null ? "artist.create" : "artist.save", $"artist:{id} {form.Lang}", ip, now, ct);
        return (id, outcome, outcome == AdminOutcome.Invalid ? "Check the culture and role." : null);
    }

    public async Task<(long? ReleaseId, AdminOutcome Outcome, string? Problem)> SaveReleaseAsync(AdminUser admin, long? releaseId,
        ReleaseForm form, IPAddress? ip, CancellationToken ct = default)
    {
        if (!admin.Can(AdminSections.Music)) return (null, AdminOutcome.NotAllowed, null);
        var problem =
            string.IsNullOrWhiteSpace(form.Title) ? "Add a title." :
            form.Title.Trim().Length > 300 ? "The title is too long (300 characters at most)." :
            form.LabelId is null ? "Choose the label." :
            !ReleaseTypes.IsValid(form.Type) ? "Choose a type." :
            !CatalogStatus.IsValidRelease(form.Status) ? "Not saved." :
            form.Description?.Length > 5000 ? "The description is too long (5,000 characters at most)." :
            BadUrl(form.ListenUrl) ? "The listening link must start with https:// or http://." :
            (form.FeaturingStart is null) != (form.FeaturingEnd is null) ? "Give both featuring dates, or neither." :
            form.FeaturingEnd < form.FeaturingStart ? "The featuring end date is before its start date." : null;
        if (problem is not null) return (null, AdminOutcome.Invalid, problem);
        var (setCover, url, imageProblem) = await UploadAsync(form.Cover, form.RemoveCover, "covers", ct);
        if (imageProblem is not null) return (null, AdminOutcome.Invalid, imageProblem);
        var now = time.GetUtcNow();
        var (id, outcome) = await store.SaveReleaseAsync(admin.UserId, releaseId, form, setCover, url, now, ct);
        if (outcome == AdminOutcome.Ok)
            await admins.LogAsync(admin.UserId, admin.Email, releaseId is null ? "release.create" : $"release.{form.Status}", $"release:{id}", ip, now, ct);
        return (id, outcome, outcome == AdminOutcome.Invalid ? "Check the label." : null);
    }

    public async Task<(int? TrackId, AdminOutcome Outcome, string? Problem)> SaveTrackAsync(AdminUser admin, long releaseId, int? trackId,
        TrackForm form, IPAddress? ip, CancellationToken ct = default)
    {
        if (!admin.Can(AdminSections.Music)) return (null, AdminOutcome.NotAllowed, null);
        int? seconds = null;
        var problem =
            string.IsNullOrWhiteSpace(form.Title) ? "Add the track title." :
            form.Title.Trim().Length > 300 ? "The track title is too long (300 characters at most)." :
            !CatalogStatus.IsValidRelease(form.Status) ? "Not saved." :
            !TryDuration(form.Duration, out seconds) ? "Write the length as minutes:seconds, like 3:45." :
            BadUrl(form.Url) ? "The track link must start with https:// or http://." : null;
        if (problem is not null) return (null, AdminOutcome.Invalid, problem);
        var now = time.GetUtcNow();
        var (id, outcome) = await store.SaveTrackAsync(admin.UserId, releaseId, trackId, form.Title!.Trim(), seconds, form.Url?.Trim(),
            form.Status, now, ct);
        if (outcome == AdminOutcome.Ok)
            await admins.LogAsync(admin.UserId, admin.Email, trackId is null ? "track.create" : $"track.{form.Status}", $"release:{releaseId} track:{id}", ip, now, ct);
        return (id, outcome, null);
    }

    public async Task<AdminOutcome> CreditAsync(AdminUser admin, long releaseId, int trackId, int artistId, string action, IPAddress? ip,
        CancellationToken ct = default)
    {
        if (!admin.Can(AdminSections.Music)) return AdminOutcome.NotAllowed;
        if (action is not ("add" or "featured" or "main" or "remove")) return AdminOutcome.Invalid;
        var now = time.GetUtcNow();
        var outcome = await store.CreditAsync(admin.UserId, trackId, artistId, action, now, ct);
        if (outcome == AdminOutcome.Ok)
            await admins.LogAsync(admin.UserId, admin.Email, $"credit.{action}", $"release:{releaseId} track:{trackId} artist:{artistId}", ip, now, ct);
        return outcome;
    }

    /// <summary>"3:45", "225" (seconds) or "1:02:03"; empty means unknown.</summary>
    public static bool TryDuration(string? text, out int? seconds)
    {
        seconds = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        var parts = text.Trim().Split(':');
        if (parts.Length > 3 || parts.Any(p => p.Length == 0 || !p.All(char.IsAsciiDigit) || p.Length > 5)) return false;
        var total = parts.Aggregate(0, (acc, p) => acc * 60 + int.Parse(p));
        if (parts.Length > 1 && parts.Skip(1).Any(p => int.Parse(p) >= 60)) return false;
        if (total > 36000) return false;
        seconds = total;
        return true;
    }

    private async Task<(bool Set, string? Url, string? Problem)> UploadAsync(byte[]? image, bool remove, string folder, CancellationToken ct)
    {
        if (image is not { Length: > 0 }) return (remove, null, null);
        if (image.Length > AdminService.MaxImageBytes) return (false, null, "The image is too large (5 MB at most).");
        var type = KreyolMusic.Core.Market.StoreRules.SniffImage(image);
        if (type is null) return (false, null, "The image must be a JPEG, PNG or WebP file.");
        try { return (true, images.PublicUrl(await images.UploadAsync(image, type, folder, ct)), null); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            return (false, null, "The image could not be uploaded. Try again in a moment.");
        }
    }

    private static bool BadUrl(string? url) =>
        !string.IsNullOrWhiteSpace(url) && (url.Trim().Length > 500
            || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u) || u.Scheme is not ("https" or "http"));
}
