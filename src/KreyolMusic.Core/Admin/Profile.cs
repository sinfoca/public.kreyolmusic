using System.Net;
using Npgsql;
using NpgsqlTypes;
using KreyolMusic.Core.Routing;
using static KreyolMusic.Core.Data.DbFunction;

namespace KreyolMusic.Core.Admin;

/// <summary>The signed-in admin's own profile (public.tprofile), as the community sees it.</summary>
public sealed record AdminProfile(Guid UserId, string? DisplayName, string Email, string? AvatarUrl, string? Bio, string Language,
    int SiteId, bool NotifyArticles, DateTimeOffset? CreatedAt, DateTimeOffset? UpdatedAt);

public sealed class ProfileForm
{
    public string? DisplayName { get; init; }
    public string? Bio { get; init; }
    public string Language { get; init; } = Languages.Default;
    public int SiteId { get; init; }
    public bool NotifyArticles { get; init; }
    public bool RemoveAvatar { get; init; }
    public byte[]? Avatar { get; init; }
}

public interface IProfileAdminStore
{
    Task<AdminProfile?> ProfileAsync(Guid userId, CancellationToken ct = default);
    Task<AdminOutcome> SaveProfileAsync(Guid userId, ProfileForm form, bool setAvatar, string? avatarUrl, DateTimeOffset now,
        CancellationToken ct = default);
}

public sealed class NpgsqlProfileAdminStore(NpgsqlDataSource db) : IProfileAdminStore
{
    public async Task<AdminProfile?> ProfileAsync(Guid userId, CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_profile_item", P("p_user_id", userId));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        return new AdminProfile(r.GetGuid(0), Str(r, 1), r.GetString(2), Str(r, 3), Str(r, 4), r.GetString(5), r.GetInt32(6),
            r.GetBoolean(7), r.IsDBNull(8) ? null : r.GetFieldValue<DateTimeOffset>(8), r.IsDBNull(9) ? null : r.GetFieldValue<DateTimeOffset>(9));
    }

    public async Task<AdminOutcome> SaveProfileAsync(Guid userId, ProfileForm f, bool setAvatar, string? avatarUrl, DateTimeOffset now,
        CancellationToken ct = default)
    {
        await using var cmd = Call(db, "fans.fn_public_admin_profile_save",
            P("p_user_id", userId), P("p_display_name", NpgsqlDbType.Text, f.DisplayName), P("p_bio", NpgsqlDbType.Text, f.Bio),
            P("p_language", f.Language), P("p_site_id", f.SiteId), P("p_notify_articles", f.NotifyArticles),
            P("p_set_avatar", setAvatar), P("p_avatar_url", NpgsqlDbType.Text, avatarUrl), P("p_now", now));
        return await cmd.ExecuteScalarAsync(ct) as string switch
        {
            "ok" => AdminOutcome.Ok,
            "not_found" => AdminOutcome.NotFound,
            _ => AdminOutcome.Invalid,
        };
    }

    private static string? Str(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
}

/// <summary>Checks and saves the signed-in admin's profile; a new photo goes to Storage (kreyolmusic/avatars/).</summary>
public sealed class ProfileAdminService(IProfileAdminStore store, IAdminStore admins, IArticleImageStore images, TimeProvider time)
{
    public const int MaxNameLength = 80;
    public const int MaxBioLength = 1000;

    public async Task<(AdminOutcome Outcome, string? Problem)> SaveAsync(AdminUser admin, ProfileForm form, IPAddress? ip,
        CancellationToken ct = default)
    {
        var name = form.DisplayName?.Trim();
        var problem =
            string.IsNullOrEmpty(name) ? "Add the name the community will see." :
            name.Length > MaxNameLength ? $"The name is too long ({MaxNameLength} characters at most)." :
            form.Bio?.Trim().Length > MaxBioLength ? $"The bio is too long ({MaxBioLength} characters at most)." :
            !Languages.IsSupported(form.Language) ? "Choose a language." : null;
        if (problem is not null) return (AdminOutcome.Invalid, problem);

        var setAvatar = form.RemoveAvatar;
        string? url = null;
        if (form.Avatar is { Length: > 0 } image)
        {
            if (image.Length > AdminService.MaxImageBytes) return (AdminOutcome.Invalid, "The image is too large (5 MB at most).");
            var type = KreyolMusic.Core.Market.StoreRules.SniffImage(image);
            if (type is null) return (AdminOutcome.Invalid, "The image must be a JPEG, PNG or WebP file.");
            try { url = images.PublicUrl(await images.UploadAsync(image, type, "avatars", ct)); setAvatar = true; }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException)
            {
                return (AdminOutcome.Invalid, "The image could not be uploaded. Try again in a moment.");
            }
        }

        var now = time.GetUtcNow();
        var clean = new ProfileForm
        {
            DisplayName = name, Bio = form.Bio?.Trim(), Language = form.Language, SiteId = form.SiteId, NotifyArticles = form.NotifyArticles,
        };
        var outcome = await store.SaveProfileAsync(admin.UserId, clean, setAvatar, url, now, ct);
        if (outcome == AdminOutcome.Ok)
            await admins.LogAsync(admin.UserId, admin.Email, "profile.save", setAvatar ? (url is null ? "photo removed" : "new photo") : null, ip, now, ct);
        return (outcome, outcome == AdminOutcome.Invalid ? "Check the community." : null);
    }
}
