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
        // The password alone opens nothing: AdminSecurityService checks the second step and logs the sign-in.
        await store.ClearFailuresAsync(normalized, ct);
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

    /// <summary>Pins a live thread to the top of the Community page as the question of the week, or unpins it (null).</summary>
    public async Task<AdminOutcome> SetWeeklyQuestionAsync(AdminUser admin, long? threadId, IPAddress? ip, CancellationToken ct = default)
    {
        if (!admin.Can(AdminSections.Community)) return AdminOutcome.NotAllowed;
        var now = time.GetUtcNow();
        var outcome = await store.SetWeeklyQuestionAsync(admin.UserId, threadId, now, ct);
        if (outcome == AdminOutcome.Ok)
            await store.LogAsync(admin.UserId, admin.Email, threadId is null ? "question.unpin" : "question.pin",
                threadId is null ? null : $"thread:{threadId}", ip, now, ct);
        return outcome;
    }

    public const int TopicNameMaxLength = 40;

    /// <summary>Adds a community topic (no key: it is made from the English name) or changes one's names, order and visibility.</summary>
    public async Task<(AdminOutcome Outcome, string? Problem)> SaveTopicAsync(AdminUser admin, string? key,
        IReadOnlyDictionary<string, string?> names, int sortOrder, bool isActive, IPAddress? ip, CancellationToken ct = default)
    {
        if (!admin.Can(AdminSections.Community)) return (AdminOutcome.NotAllowed, null);
        var clean = Routing.Languages.All.Select(l => (Lang: l, Name: names.GetValueOrDefault(l)?.Trim() ?? ""))
            .Where(n => n.Name.Length > 0).ToDictionary(n => n.Lang, n => n.Name);
        if (!clean.TryGetValue("en", out var english)) return (AdminOutcome.Invalid, "Add the English name.");
        if (clean.Values.Any(n => n.Length > TopicNameMaxLength))
            return (AdminOutcome.Invalid, $"A topic name is {TopicNameMaxLength} characters at most.");
        var isNew = string.IsNullOrEmpty(key);
        if (isNew) key = Routing.Slug.From(english, "topic");

        var now = time.GetUtcNow();
        var outcome = await store.SaveTopicAsync(admin.UserId, new Social.Topic(key!, clean, Math.Clamp(sortOrder, 0, 9999), isActive), isNew, now, ct);
        if (outcome == AdminOutcome.Ok)
            await store.LogAsync(admin.UserId, admin.Email, isNew ? "topic.create" : "topic.edit", key, ip, now, ct);
        return (outcome, outcome == AdminOutcome.Invalid ? "There is already a topic with that name, or the name has no letters." : null);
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
        if (HeroProblem(form.HeroDate, form.HeroEnd) is { } hero) return (null, AdminOutcome.Invalid, hero);
        var body = html.Clean(form.Body);
        if (body is null) return (null, AdminOutcome.Invalid, "Write the article's text.");

        var setMedia = form.RemoveImage;
        string? mediaPath = null;
        if (form.Image is { Length: > 0 } image)
        {
            if (image.Length > MaxImageBytes) return (null, AdminOutcome.Invalid, "The image is too large (5 MB at most).");
            var type = KreyolMusic.Core.Market.StoreRules.SniffImage(image);
            if (type is null) return (null, AdminOutcome.Invalid, "The image must be a JPEG, PNG or WebP file.");
            try { mediaPath = await images.UploadAsync(image, type, "img", ct); }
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

    /// <summary>Saves an event from the editor: checks it, cleans the description, uploads a new image, then writes it and logs it.</summary>
    public async Task<(long? EventId, AdminOutcome Outcome, string? Problem)> SaveEventAsync(AdminUser admin, long? eventId,
        EventForm form, IPAddress? ip, CancellationToken ct = default)
    {
        if (!admin.Can(AdminSections.Events)) return (null, AdminOutcome.NotAllowed, null);
        string? Fail(string problem) => problem;
        var problem =
            string.IsNullOrWhiteSpace(form.Title) ? Fail("Add a title.") :
            form.Title.Trim().Length > 300 ? Fail("The title is too long (300 characters at most).") :
            string.IsNullOrWhiteSpace(form.Summary) ? Fail("Add a short description.") :
            form.Summary.Length > 1000 ? Fail("The short description is too long (1,000 characters at most).") :
            !EventKinds.IsValid(form.Kind) ? Fail("Choose a category.") :
            form.Kind == EventKinds.Show && form.ShowId is null ? Fail("Choose the show this episode belongs to.") :
            form.Start is null ? Fail("Add the start date.") :
            EventDatesProblem(form.Start, form.End) is { } dates ? Fail(dates) :
            HeroProblem(form.HeroDate, form.HeroEnd) is { } hero ? Fail(hero) :
            form.PlaceIncomplete ? Fail("Choose the country and the city, or leave the whole place empty.") :
            form.Place?.Venue?.Length > Content.EventPlace.MaxVenue ? Fail("The venue name is too long (120 characters at most).") :
            form.Place?.Address?.Length > Content.EventPlace.MaxAddress ? Fail("The address is too long (200 characters at most).") :
            form.ActionText?.Length > 60 ? Fail("The button label is too long (60 characters at most).") :
            BadUrl(form.ActionUrl) ? Fail("The action link must start with https:// or http://.") :
            BadUrl(form.XUrl) || BadUrl(form.InstagramUrl) || BadUrl(form.FacebookUrl) || BadUrl(form.TiktokUrl)
                ? Fail("Social links must start with https:// or http://.") :
            !ArticleActions.IsValid(form.Action) ? Fail("Not saved.") : null;
        if (problem is not null) return (null, AdminOutcome.Invalid, problem);
        var body = html.Clean(form.Body);

        var setMedia = form.RemoveImage;
        string? mediaUrl = null;
        if (form.Image is { Length: > 0 } image)
        {
            if (image.Length > MaxImageBytes) return (null, AdminOutcome.Invalid, "The image is too large (5 MB at most).");
            var type = KreyolMusic.Core.Market.StoreRules.SniffImage(image);
            if (type is null) return (null, AdminOutcome.Invalid, "The image must be a JPEG, PNG or WebP file.");
            try { mediaUrl = images.PublicUrl(await images.UploadAsync(image, type, "events", ct)); }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException)
            {
                return (null, AdminOutcome.Invalid, "The image could not be uploaded. Try again in a moment.");
            }
            setMedia = true;
        }

        var now = time.GetUtcNow();
        var (id, outcome) = await store.SaveEventAsync(admin.UserId, eventId, form, body, setMedia, mediaUrl, now, ct);
        if (outcome == AdminOutcome.Ok)
        {
            await store.SaveEventPlaceAsync(admin.UserId, id!.Value, form.Place, now, ct);
            await store.LogAsync(admin.UserId, admin.Email, eventId is null ? "event.create" : $"event.{form.Action}",
                $"event:{id} {form.Lang}", ip, now, ct);
        }
        return (id, outcome, outcome == AdminOutcome.Invalid ? "Check the culture, category and show." : null);
    }

    /// <summary>Takes every past event (not historical) that still awaits review offline. Null when not allowed.</summary>
    public async Task<int?> OfflineStaleEventsAsync(AdminUser admin, IPAddress? ip, CancellationToken ct = default)
    {
        if (!admin.Can(AdminSections.Events)) return null;
        var now = time.GetUtcNow();
        var count = await store.OfflineStaleEventsAsync(admin.UserId, DateOnly.FromDateTime(now.UtcDateTime), ct);
        if (count < 0) return null;
        if (count > 0) await store.LogAsync(admin.UserId, admin.Email, "event.offline_stale", $"{count} events", ip, now, ct);
        return count;
    }

    /// <summary>What is wrong with an event's own dates, naming them: the hero dates sit on the same form. Null when fine.</summary>
    public static string? EventDatesProblem(DateOnly? start, DateOnly? end) =>
        end < start ? $"The event's end date ({Day(end)}) is before the event's start date ({Day(start)})." : null;

    /// <summary>What is wrong with the days on the home page. Null when fine.</summary>
    public static string? HeroProblem(DateOnly? from, DateOnly? to) =>
        to is null ? null :
        from is null ? "Add the hero start date, or leave the hero end date empty." :
        to < from ? $"The hero end date ({Day(to)}) is before the hero start date ({Day(from)})." : null;

    private static string? Day(DateOnly? d) => d?.ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture);

    private static bool BadUrl(string? url) =>
        !string.IsNullOrWhiteSpace(url) && (url.Trim().Length > 500
            || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u) || u.Scheme is not ("https" or "http"));
}
