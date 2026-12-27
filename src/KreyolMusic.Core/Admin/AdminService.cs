using System.Net;
using KreyolMusic.Core.Fans;

namespace KreyolMusic.Core.Admin;

/// <summary>Admin sign-in and admin actions. Every action is checked against the database again
/// (the functions refuse an admin without the section) and written to the admin log.</summary>
public sealed class AdminService(IAdminStore store, IPasswordAuth auth, TimeProvider time, IArticleImageStore images,
    ArticleHtml html)
{
    public const int MaxFailures = 5;
    public static readonly TimeSpan LockoutWindow = TimeSpan.FromMinutes(15);

    public async Task<(AdminSignIn Result, AdminUser? Admin)> SignInAsync(string? email, string? password, IPAddress? ip,
        CancellationToken ct = default)
    {
        var normalized = FanCrypto.NormalizeEmail(email);
        if (normalized is null || string.IsNullOrEmpty(password) || password.Length > 200) return (AdminSignIn.WrongPassword, null);
        var now = time.GetUtcNow();
        if (await store.CountFailuresAsync(normalized, now - LockoutWindow, ct) >= MaxFailures)
        {
            await store.LogAsync(null, normalized, "signin.locked", null, ip, now, ct);
            return (AdminSignIn.Locked, null);
        }

        AuthAccount? account;
        try { account = await auth.CheckAsync(normalized, password, ct); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            return (AdminSignIn.Unavailable, null);
        }

        if (account is null)
        {
            await store.RecordFailureAsync(normalized, ip, now, ct);
            await store.LogAsync(null, normalized, "signin.failed", null, ip, now, ct);
            return (AdminSignIn.WrongPassword, null);
        }

        var admin = await store.GetAsync(account.UserId, ct);
        if (admin is null)
        {
            await store.LogAsync(account.UserId, normalized, "signin.not_admin", null, ip, now, ct);
            return (AdminSignIn.NotAdmin, null);
        }
        await store.ClearFailuresAsync(normalized, ct);
        await store.LogAsync(admin.UserId, admin.Email, "signin", null, ip, now, ct);
        return (AdminSignIn.Ok, admin);
    }

    public async Task<AdminOutcome> SetCommentStatusAsync(AdminUser admin, string kind, long id, string status, IPAddress? ip,
        CancellationToken ct = default)
    {
        if (!admin.Can(AdminSections.Community)) return AdminOutcome.NotAllowed;
        var now = time.GetUtcNow();
        var outcome = await store.SetSocialStatusAsync(admin.UserId, kind, id, status, now, ct);
        if (outcome == AdminOutcome.Ok) await store.LogAsync(admin.UserId, admin.Email, $"community.{status}", $"{kind}:{id}", ip, now, ct);
        return outcome;
    }

    public async Task<AdminOutcome> SetBusinessStatusAsync(AdminUser admin, long storeId, string status, IPAddress? ip,
        CancellationToken ct = default)
    {
        if (!admin.Can(AdminSections.Business)) return AdminOutcome.NotAllowed;
        var now = time.GetUtcNow();
        var outcome = await store.SetBusinessStatusAsync(admin.UserId, storeId, status, now, ct);
        if (outcome == AdminOutcome.Ok) await store.LogAsync(admin.UserId, admin.Email, $"business.{status}", $"store:{storeId}", ip, now, ct);
        return outcome;
    }

    public async Task<AdminOutcome> SaveAccessAsync(AdminUser owner, Guid userId, IEnumerable<string>? sections, bool isOwner,
        IPAddress? ip, CancellationToken ct = default)
    {
        if (!owner.IsOwner) return AdminOutcome.NotAllowed;
        var clean = (sections ?? []).Where(AdminSections.IsValid).Distinct().OrderBy(s => AdminSections.All.ToList().IndexOf(s)).ToList();
        var now = time.GetUtcNow();
        var outcome = await store.SaveAccessAsync(owner.UserId, userId, clean, isOwner, now, ct);
        if (outcome == AdminOutcome.Ok)
            await store.LogAsync(owner.UserId, owner.Email, "admins.access",
                $"{userId}: {(isOwner ? "owner" : string.Join(",", clean))}", ip, now, ct);
        return outcome;
    }

    public const int MaxImageBytes = 5 * 1024 * 1024;

    /// <summary>Saves an article from the editor: cleans the body, uploads a new image, then writes it and logs it.</summary>
    public async Task<(long? NewsId, AdminOutcome Outcome, string? Problem)> SaveArticleAsync(AdminUser admin, long? newsId,
        ArticleForm form, IPAddress? ip, CancellationToken ct = default)
    {
        if (!admin.Can(AdminSections.News)) return (null, AdminOutcome.NotAllowed, null);
        if (string.IsNullOrWhiteSpace(form.Title)) return (null, AdminOutcome.Invalid, "Add a title.");
        if (form.Title.Trim().Length > 300) return (null, AdminOutcome.Invalid, "The title is too long (300 characters at most).");
        if (form.Summary?.Length > 600) return (null, AdminOutcome.Invalid, "The short description is too long (600 characters at most).");
        if (!ArticleActions.IsValid(form.Action)) return (null, AdminOutcome.Invalid, null);
        var body = html.Clean(form.Body);
        if (body is null) return (null, AdminOutcome.Invalid, "Write the article's text.");

        var setMedia = form.RemoveImage;
        string? mediaPath = null;
        if (form.Image is { Length: > 0 } image)
        {
            if (image.Length > MaxImageBytes) return (null, AdminOutcome.Invalid, "The image is too large (5 MB at most).");
            var type = KreyolMusic.Core.Market.StoreRules.SniffImage(image);
            if (type is null) return (null, AdminOutcome.Invalid, "The image must be a JPEG, PNG or WebP file.");
            try { mediaPath = await images.UploadAsync(image, type, ct); }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException)
            {
                return (null, AdminOutcome.Invalid, "The image could not be uploaded. Try again in a moment.");
            }
            setMedia = true;
        }

        var now = time.GetUtcNow();
        var (id, outcome) = await store.SaveArticleAsync(admin.UserId, newsId, form, body, setMedia, mediaPath, now, ct);
        if (outcome == AdminOutcome.Ok)
            await store.LogAsync(admin.UserId, admin.Email, newsId is null ? "article.create" : $"article.{form.Action}",
                $"news:{id} {form.Lang}", ip, now, ct);
        return (id, outcome, outcome == AdminOutcome.Invalid ? "Check the culture and category." : null);
    }
}
