using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using KreyolMusic.Core.Content;
using KreyolMusic.Core.Fans;
using KreyolMusic.Core.Playlists;
using Microsoft.Extensions.Options;

namespace KreyolMusic.Core.Social;

public enum SocialOutcome { Ok, NotAllowed, Suspended, Paused, NotFound, Invalid, TooMany, NoTopic, BadPoll, PollHasVotes }

public sealed record SocialResult<T>(SocialOutcome Outcome, T? Value = default)
{
    public bool Ok => Outcome == SocialOutcome.Ok;
}

public sealed class SocialOptions
{
    public const string Section = "Social";

    /// <summary>Comments plus threads one fan may post per <see cref="PostWindow"/>.</summary>
    public int MaxPostsPerWindow { get; set; } = 10;
    public TimeSpan PostWindow { get; set; } = TimeSpan.FromMinutes(10);
    public int CommentMaxLength { get; set; } = 2000;
    public int ThreadTitleMaxLength { get; set; } = 140;
    public int ThreadBodyMaxLength { get; set; } = 5000;
}

/// <summary>The rules for fan comments, reactions and threads. What a fan writes waits (Inactive) until a moderator or admin
/// makes it Active, and they can switch it back at any time. Only a trusted fan's comments go live at once, unless they hold
/// a link, a phone number or an email address; the team reads those afterwards (database/fans/041_fan_connections.sql).</summary>
public sealed partial class SocialService(
    ISocialStore social,
    IFanStore fans,
    IContentRepository content,
    IEventRepository events,
    IPlaylistStore playlists,
    IFanConnectionStore connections,
    IOptions<SocialOptions> options,
    TimeProvider time)
{
    private readonly SocialOptions _o = options.Value;

    public async Task<SocialResult<Comment>> AddCommentAsync(Guid memberId, string targetType, long targetId,
        string? body, CancellationToken ct = default)
    {
        var (author, problem) = await AuthorAsync(memberId, ct);
        if (author is null) return new(problem);
        if (!await TargetIsOpenAsync(targetType, targetId, author, ct)) return new(SocialOutcome.NotFound);

        var text = CleanText(body, _o.CommentMaxLength);
        if (text is null) return new(SocialOutcome.Invalid);
        if (await OverPostLimitAsync(memberId, ct)) return new(SocialOutcome.TooMany);

        return new(SocialOutcome.Ok, await social.AddCommentAsync(targetType, targetId, memberId, text, IsPlain(text), time.GetUtcNow(), ct));
    }

    public async Task<SocialResult<bool>> ToggleReactionAsync(Guid memberId, string targetType, long targetId,
        string? emoji, CancellationToken ct = default)
    {
        if (!Reactions.IsValid(emoji)) return new(SocialOutcome.Invalid);
        var (author, problem) = await AuthorAsync(memberId, ct);
        if (author is null) return new(problem);
        if (!await TargetIsOpenAsync(targetType, targetId, author, ct)) return new(SocialOutcome.NotFound);
        return new(SocialOutcome.Ok,
            await social.ToggleReactionAsync(targetType, targetId, memberId, emoji!, time.GetUtcNow(), ct));
    }

    public async Task<SocialResult<CommunityThread>> StartThreadAsync(Guid memberId, string? title, string? body,
        string lang, int? siteId, string? topicKey, IEnumerable<string?>? pollOptions = null, CancellationToken ct = default)
    {
        var (author, problem) = await AuthorAsync(memberId, ct);
        if (author is null) return new(problem);

        var cleanTitle = CleanText(title, _o.ThreadTitleMaxLength, singleLine: true);
        var cleanBody = CleanText(body, _o.ThreadBodyMaxLength);
        if (cleanTitle is null || cleanTitle.Length < 3 || cleanBody is null) return new(SocialOutcome.Invalid);
        var topics = (await social.ListTopicsAsync(ct)).Where(t => t.IsActive).ToList();
        var topic = topics.FirstOrDefault(t => t.Key == topicKey);
        if (topic is null && topics.Count > 0) return new(SocialOutcome.NoTopic);
        var poll = CleanPoll(pollOptions);
        if (poll is null) return new(SocialOutcome.BadPoll);
        if (await OverPostLimitAsync(memberId, ct)) return new(SocialOutcome.TooMany);

        return new(SocialOutcome.Ok,
            await social.AddThreadAsync(memberId, siteId, topic?.Key, lang, cleanTitle, cleanBody, poll, time.GetUtcNow(), ct));
    }

    /// <summary>Adds a poll to a thread, or changes its answers while nobody has voted. The author's thread then waits
    /// for approval again, because the answers are text the public will see.</summary>
    public async Task<SocialOutcome> SavePollAsync(Guid memberId, long threadId, IEnumerable<string?>? options, CancellationToken ct = default)
    {
        var (author, problem) = await AuthorAsync(memberId, ct);
        if (author is null) return problem;
        if (CleanPoll(options) is not { Count: > 0 } poll) return SocialOutcome.BadPoll;
        // A refused thread doesn't go back to the waiting list because its author changes the poll.
        if (!author.CanModerate && await social.GetThreadAsync(threadId, ct) is { IsRefused: true }) return SocialOutcome.NotAllowed;
        return await social.SavePollAsync(threadId, memberId, poll, time.GetUtcNow(), ct) switch
        {
            "ok" => SocialOutcome.Ok,
            "voted" => SocialOutcome.PollHasVotes,
            "invalid" => SocialOutcome.BadPoll,
            "not_found" => SocialOutcome.NotFound,
            _ => SocialOutcome.NotAllowed,
        };
    }

    /// <summary>One vote per fan; voting again moves it to the other answer.</summary>
    public async Task<SocialOutcome> VoteAsync(Guid memberId, long threadId, long optionId, CancellationToken ct = default)
    {
        var (author, problem) = await AuthorAsync(memberId, ct);
        if (author is null) return problem;
        if (await GetVisibleThreadAsync(threadId, author, ct) is null) return SocialOutcome.NotFound;
        return await social.VoteAsync(threadId, memberId, optionId, time.GetUtcNow(), ct) ? SocialOutcome.Ok : SocialOutcome.NotFound;
    }

    /// <summary>The filled-in answers, cleaned. Empty when none were given; null when they don't make a poll
    /// (one answer, too many, too long, or the same one twice).</summary>
    internal static IReadOnlyList<string>? CleanPoll(IEnumerable<string?>? options)
    {
        var given = (options ?? []).Where(o => !string.IsNullOrWhiteSpace(o)).ToList();
        if (given.Count == 0) return [];
        var clean = given.Select(o => CleanText(o, Poll.LabelMaxLength, singleLine: true)).OfType<string>().ToList();
        return clean.Count == given.Count && clean.Count is >= Poll.MinOptions and <= Poll.MaxOptions
            && clean.Distinct(StringComparer.OrdinalIgnoreCase).Count() == clean.Count ? clean : null;
    }

    /// <summary>A thread page is visible when the thread is active, or to its author and moderators.</summary>
    public async Task<CommunityThread?> GetVisibleThreadAsync(long threadId, Member? viewer, CancellationToken ct = default)
    {
        var t = await social.GetThreadAsync(threadId, ct);
        if (t is null) return null;
        if (t.IsActive || viewer is not null && (viewer.MemberId == t.MemberId || viewer.CanModerate)) return t;
        return null;
    }

    /// <summary>Fans can talk about a playlist while it is shared: not when it is private or taken down.</summary>
    public async Task<bool> IsPlaylistOpenAsync(long playlistId, Member? viewer, CancellationToken ct = default) =>
        await playlists.GetAsync(playlistId, viewer?.MemberId, ct) is { IsShared: true };

    public async Task<SocialOutcome> SetStatusAsync(Guid moderatorId, string kind, long id, string status,
        IPAddress? ip, string? userAgent, CancellationToken ct = default)
    {
        var moderator = await fans.GetMemberByIdAsync(moderatorId, ct);
        if (moderator is null || !moderator.CanModerate || moderator.Status != MemberStatus.Active)
            return SocialOutcome.NotAllowed;
        if (kind is not ("comment" or "thread") || !ContentStatus.IsValid(status)) return SocialOutcome.Invalid;

        var now = time.GetUtcNow();
        if (!await social.SetStatusAsync(kind, id, status, moderatorId, now, ct)) return SocialOutcome.NotFound;
        await fans.AuditAsync(new AuditEntry($"moderation.{status}", moderatorId, moderator.Email, ip, userAgent,
            $"{kind}:{id}"), now, ct);
        return SocialOutcome.Ok;
    }

    /// <summary>A moderator read a live post, or a report about a fan, and it stays.</summary>
    public async Task<SocialOutcome> CheckedAsync(Guid moderatorId, string kind, long id, Guid? fanId, IPAddress? ip, string? userAgent,
        CancellationToken ct = default)
    {
        if (await fans.GetMemberByIdAsync(moderatorId, ct) is not { CanModerate: true, Status: MemberStatus.Active } moderator) return SocialOutcome.NotAllowed;
        var now = time.GetUtcNow();
        switch (await connections.CheckedAsync(moderatorId, kind, id, fanId, now, ct))
        {
            case "ok": break;
            case "not_allowed": return SocialOutcome.NotAllowed;
            default: return SocialOutcome.Ok; // someone else was first
        }
        await fans.AuditAsync(new AuditEntry("moderation.checked", moderatorId, moderator.Email, ip, userAgent, kind == "fan" ? $"fan:{fanId}" : $"{kind}:{id}"), now, ct);
        return SocialOutcome.Ok;
    }

    /// <summary>When an admin's pause on this fan's posting ends; null when they may post.</summary>
    public Task<DateTimeOffset?> PausedUntilAsync(Guid memberId, CancellationToken ct = default) =>
        social.GetPausedUntilAsync(memberId, time.GetUtcNow(), ct);

    private async Task<(Member? Member, SocialOutcome Problem)> AuthorAsync(Guid memberId, CancellationToken ct)
    {
        var m = await fans.GetMemberByIdAsync(memberId, ct);
        return m?.Status switch
        {
            MemberStatus.Active when await PausedUntilAsync(memberId, ct) is not null => (null, SocialOutcome.Paused),
            MemberStatus.Active => (m, SocialOutcome.Ok),
            MemberStatus.Suspended => (null, SocialOutcome.Suspended),
            _ => (null, SocialOutcome.NotAllowed), // unknown member, or profile not completed
        };
    }

    private async Task<bool> TargetIsOpenAsync(string targetType, long targetId, Member viewer, CancellationToken ct) =>
        targetType switch
        {
            TargetType.News => await content.GetArticleAsync(targetId, "en", ct) is not null,
            TargetType.Event => await events.GetEventAsync(targetId, "en", ct) is not null,
            TargetType.Thread => await GetVisibleThreadAsync(targetId, viewer, ct) is not null,
            TargetType.Playlist => await IsPlaylistOpenAsync(targetId, viewer, ct),
            _ => false,
        };

    private async Task<bool> OverPostLimitAsync(Guid memberId, CancellationToken ct) =>
        await social.CountRecentPostsAsync(memberId, time.GetUtcNow() - _o.PostWindow, ct) >= _o.MaxPostsPerWindow;

    /// <summary>Plain text only: trims, normalizes line endings, drops control characters, and allows
    /// at most one blank line in a row. Null when empty or too long.</summary>
    internal static string? CleanText(string? input, int maxLength, bool singleLine = false)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var s = input.Replace("\r\n", "\n").Replace('\r', '\n').Normalize(NormalizationForm.FormC);
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s)
        {
            if (ch == '\n') sb.Append(singleLine ? ' ' : '\n');
            else if (ch == '\t') sb.Append(' ');
            else if (!char.IsControl(ch) && ch is not ('\u200B' or '\u202E' or '\u202D')) sb.Append(ch);
        }
        s = ManyBlankLines().Replace(sb.ToString(), "\n\n");
        s = singleLine ? Spaces().Replace(s, " ").Trim() : s.Trim();
        if (s.Length == 0 || s.Length > maxLength) return null;
        return s;
    }

    /// <summary>False when the text holds a link, a phone number or an email address: those always wait for approval.</summary>
    internal static bool IsPlain(string text) =>
        !Links().IsMatch(text) && !Phone().IsMatch(Years().Replace(text, ""));

    // An address with or without https://, an email address, or a name of an app that is followed by a handle.
    [GeneratedRegex(@"https?:|www\.|[^\s@]+@[^\s@]+\.\p{L}{2,}|(^|[^\p{L}\d])@[\w.]{3,}|[\p{L}\d-]+\.(com|net|org|info|biz|ca|fr|ht|io|co|me|tv|gg|ly|us|uk|eu|link|app|xyz|shop|online|site|store|club|live|page|dev|top|ru|cn|br|mx|es|pt|jp|be|ch|de|gp|mq|re|mu|sc|dm|lc|tt)(?![\p{L}\d])|[\p{L}\d-]+\.\p{L}{2,}/", RegexOptions.IgnoreCase)]
    private static partial Regex Links();
    [GeneratedRegex(@"\d(?:[\s().\-–+/]{0,3}\d){6,}")] private static partial Regex Phone();
    /// <summary>"1998-2004" is a time, not a phone number.</summary>
    [GeneratedRegex(@"(?<!\d)(19|20)\d\d\s?[-–/]\s?(19|20)\d\d(?!\d)")] private static partial Regex Years();

    [GeneratedRegex(@"\n[ \t]*\n(?:[ \t]*\n)+")] private static partial Regex ManyBlankLines();
    [GeneratedRegex(@"\s{2,}")] private static partial Regex Spaces();
}
