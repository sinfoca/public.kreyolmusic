namespace KreyolMusic.Core.Social;

/// <summary>Visibility of a comment, thread or reply. It starts Inactive (waiting), except a trusted fan's comment, and a
/// moderator or admin makes it Active. Setting a post back to Inactive refuses it: it then reads as Refused.</summary>
public static class ContentStatus
{
    public const string Active = "active";
    public const string Inactive = "inactive";

    /// <summary>Only read, never set: Inactive because a moderator refused it or took it down.</summary>
    public const string Refused = "refused";

    /// <summary>What a moderator can set.</summary>
    public static bool IsValid(string? s) => s is Active or Inactive;

    /// <summary>A list on the moderation pages, never a status: live replies of trusted fans that nobody on the team has read
    /// yet, and everything fans reported.</summary>
    public const string Check = "check";

    /// <summary>A list on the moderation pages; the waiting posts for anything unknown.</summary>
    public static string List(string? s) => s is Active or Refused or Check ? s : Inactive;
}

/// <summary>What a comment or reaction is attached to.</summary>
public static class TargetType
{
    public const string News = "news";
    public const string Event = "event";
    public const string Thread = "thread";
    public const string Playlist = "playlist";

    public static bool IsValid(string? t) => t is News or Event or Thread or Playlist;
}

/// <summary>The emoji fans can react with. Stored by key so the database never holds raw emoji.</summary>
public static class Reactions
{
    public static readonly IReadOnlyList<(string Key, string Emoji)> All =
    [
        ("like", "👍"), ("love", "❤️"), ("fire", "🔥"), ("clap", "👏"), ("laugh", "😂"),
    ];

    public static bool IsValid(string? key) => All.Any(r => r.Key == key);
}

/// <summary>What a community thread is about: one per thread, from the list in fans.topic that admins edit.</summary>
public sealed record Topic(string Key, IReadOnlyDictionary<string, string> Names, int SortOrder, bool IsActive)
{
    /// <summary>The name in a language, or in English when it has none.</summary>
    public string Name(string lang) =>
        Names.TryGetValue(lang, out var n) && n.Length > 0 ? n : Names.GetValueOrDefault("en", Key);
}

public sealed record Comment
{
    public long CommentId { get; init; }
    public required string TargetType { get; init; }
    public long TargetId { get; init; }
    public Guid MemberId { get; init; }
    public required string AuthorName { get; init; }
    public required string Body { get; init; }
    public required string Status { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public bool IsActive => Status == ContentStatus.Active;
    public bool IsRefused => Status == ContentStatus.Refused;
}

public sealed record CommunityThread
{
    public long ThreadId { get; init; }
    public Guid MemberId { get; init; }
    public required string AuthorName { get; init; }
    public int? SiteId { get; init; }

    /// <summary>Null for threads posted before topics existed.</summary>
    public string? TopicKey { get; init; }
    public required string Lang { get; init; }
    public required string Title { get; init; }
    public required string Body { get; init; }
    public required string Status { get; init; }
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>Active replies only.</summary>
    public int ReplyCount { get; init; }
    public DateTimeOffset LastActivityAt { get; init; }
    public bool IsActive => Status == ContentStatus.Active;
    public bool IsRefused => Status == ContentStatus.Refused;

    /// <summary>The automatic translation into the page's language, when there is one. Addresses keep the original title.</summary>
    public ThreadTranslation? Translation { get; init; }
    public string ShownTitle => Translation?.Title ?? Title;
    public string ShownBody => Translation?.Body ?? Body;
    public string ShownLang => Translation?.Lang ?? Lang;
}

public sealed record ThreadTranslation(string Lang, string Title, string Body);

/// <summary>One answer of a poll, how many fans picked it, and whether the viewer did.</summary>
public sealed record PollOption(long OptionId, string Label, int Votes, bool IsMine)
{
    /// <summary>The automatic translation into the visitor's language, when there is one.</summary>
    public string? Translation { get; init; }
    public string ShownLabel => Translation ?? Label;
}

/// <summary>The answers on a thread whose title is the question. A fan picks one and can change it.</summary>
public sealed record Poll(IReadOnlyList<PollOption> Options)
{
    public const int MinOptions = 2;
    public const int MaxOptions = 6;
    public const int LabelMaxLength = 80;

    public int Votes => Options.Sum(o => o.Votes);
    public bool HasVoted => Options.Any(o => o.IsMine);
    public int PercentOf(PollOption o) => Votes == 0 ? 0 : (int)Math.Round(100.0 * o.Votes / Votes, MidpointRounding.AwayFromZero);
}

/// <summary>Reaction counts on one target, and which ones the current fan has added.</summary>
public sealed record ReactionSummary(IReadOnlyDictionary<string, int> Counts, IReadOnlySet<string> Mine)
{
    public static readonly ReactionSummary Empty = new(new Dictionary<string, int>(), new HashSet<string>());
    public int CountOf(string key) => Counts.TryGetValue(key, out var n) ? n : 0;
}

/// <summary>A row on the moderation page: a comment, reply or thread.</summary>
public sealed record ModerationItem
{
    public required string Kind { get; init; } // "comment" or "thread"; on the To check list also "fan", a report about the author
    public long Id { get; init; }
    public required string TargetType { get; init; }
    public long TargetId { get; init; }
    public required string AuthorName { get; init; }
    public required string AuthorEmail { get; init; }
    public Guid AuthorId { get; init; }
    public string? Title { get; init; }
    public required string Body { get; init; }
    public required string Status { get; init; }
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>On the To check list: how many fans reported it, and their reasons (ReportReason).</summary>
    public int Reports { get; init; }
    public IReadOnlyList<string> Reasons { get; init; } = [];
}
