namespace KreyolMusic.Core.Admin;

/// <summary>The parts of the site an admin can be given. Owners manage every section and the admins.</summary>
public static class AdminSections
{
    public const string Music = "music";
    public const string Artists = "artists";
    public const string Events = "events";
    public const string News = "news";
    public const string Community = "community";
    public const string Business = "business";

    public static readonly IReadOnlyList<string> All = [Music, Artists, Events, News, Community, Business];

    public static bool IsValid(string? section) => section is not null && All.Contains(section);

    public static string Label(string section) => section switch
    {
        Music => "Music",
        Artists => "Artists",
        Events => "Events",
        News => "Articles",
        Community => "Community",
        Business => "Business",
        _ => section,
    };

    /// <summary>The sections managed on the current kreyolmusic.com admin for now, with their page there.</summary>
    /// <summary>Sections still managed on the current kreyolmusic.com admin (none left).</summary>
    public static string? LegacyPath(string section) => null;
}

/// <summary>An admin: a profile whose role is 'admin' on the current site, with what they may manage here.</summary>
public sealed record AdminUser(Guid UserId, string DisplayName, string Email, IReadOnlyList<string> Sections, bool IsOwner)
{
    public bool Can(string section) => IsOwner || Sections.Contains(section);
}

public sealed record AdminLogEntry(long LogId, Guid? UserId, string? Email, string Action, string? Detail, DateTimeOffset CreatedAt);

public enum AdminOutcome { Ok, NotAllowed, NotFound, Invalid, LastOwner }

/// <summary>A Supabase Auth account whose email and password matched.</summary>
public sealed record AuthAccount(Guid UserId, string Email);

/// <summary>An admin's two-factor set-up. SessionStamp changes when every session of theirs must end.</summary>
public sealed record AdminSecurity(string? TotpSecret, DateTimeOffset? EnrolledAt, int RecoveryLeft, Guid SessionStamp)
{
    public bool IsEnrolled => TotpSecret is not null;
}

/// <summary>What an emailed link is for: 'reset' (a new password) or 'invite' (become an admin).</summary>
public sealed record AdminLink(string Kind, string Email, string? DisplayName, bool HasAccount)
{
    public const string Reset = "reset";
    public const string Invite = "invite";
}

/// <summary>An invitation that hasn't been accepted yet.</summary>
public sealed record AdminInvite(long LinkId, string Email, string? DisplayName, IReadOnlyList<string> Sections, bool IsOwner,
    DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt);

public enum AdminCode { Ok, Wrong, Locked }

public enum AdminSignIn { Ok, WrongPassword, Locked, NotAdmin, Unavailable }

/// <summary>An article's state, worked out from its two status columns. Only 'live' shows on the public site.</summary>
public static class ArticleStates
{
    public const string Live = "live";
    public const string Pending = "pending";
    public const string Offline = "offline";
    public const string Removed = "removed";

    public static readonly IReadOnlyList<string> All = [Live, Pending, Offline, Removed];

    public static bool IsValid(string? s) => s is not null && All.Contains(s);

    public static string Label(string s) => s switch
    {
        Live => "Live",
        Pending => "Awaiting review",
        Offline => "Offline",
        Removed => "Removed",
        _ => s,
    };
}

/// <summary>Filters for the Articles list. Null / empty means no filter; SiteId 0 is "General".</summary>
public sealed record AdminArticleQuery(string? State = null, int? SiteId = null, int? SubcategoryId = null, string? Lang = null,
    string? Search = null, DateOnly? From = null, DateOnly? To = null, string? Author = null, int Page = 1, int PageSize = 25);

public sealed record AdminArticle(long NewsId, int SiteId, string SiteName, string? Title, string? OriginalLang,
    IReadOnlyList<string> Langs, int? SubcategoryId, string? Subcategory, string? Category, string? AuthorName, string State,
    DateTimeOffset? CreatedAt, DateTimeOffset? PublishedAt);

public sealed record AdminArticlePage(IReadOnlyList<AdminArticle> Items, long Total, int Page, int PageSize)
{
    public int PageCount => (int)Math.Max(1, (Total + PageSize - 1) / PageSize);
}

/// <summary>An article as the editor shows it, with its text in one language.</summary>
public sealed record AdminArticleDraft(long NewsId, int SiteId, int? SubcategoryId, string State, string? MediaPath,
    DateOnly? HeroDate, bool IsBreaking, string? AuthorName, DateTimeOffset? CreatedAt, DateTimeOffset? PublishedAt,
    string? Lang, string? Title, string? Summary, string? Body, string? OriginalLang, IReadOnlyList<string> Langs,
    DateOnly? HeroEnd);

/// <summary>What the editor saves. Action: publish, review, offline or keep.</summary>
public sealed record ArticleForm
{
    public int SiteId { get; init; }
    public int? SubcategoryId { get; init; }
    public string Lang { get; init; } = "en";
    public string? Title { get; init; }
    public string? Summary { get; init; }
    public string? Body { get; init; }
    public DateOnly? HeroDate { get; init; }

    /// <summary>The last day on the home page. Null: HeroDate only.</summary>
    public DateOnly? HeroEnd { get; init; }
    public bool IsBreaking { get; init; }
    public string Action { get; init; } = ArticleActions.Keep;
    public bool RefreshTranslations { get; init; }
    public bool RemoveImage { get; init; }
    public byte[]? Image { get; init; }
}

public static class ArticleActions
{
    public const string Publish = "publish";
    public const string Review = "review";
    public const string Offline = "offline";
    public const string Keep = "keep";
    public static bool IsValid(string? a) => a is Publish or Review or Offline or Keep;
}

/// <summary>Uploads an article's image to the same Supabase Storage folder the current admin uses.</summary>
public interface IArticleImageStore
{
    /// <summary>The stored path, such as "kreyolmusic/img/{guid}.jpg" (folder "img"; events use "events").</summary>
    Task<string> UploadAsync(byte[] bytes, string contentType, string folder = "img", CancellationToken ct = default);

    /// <summary>The public address of a stored path (events keep full addresses, like the current admin).</summary>
    string PublicUrl(string path);
}

/// <summary>Fan figures for the dashboard: totals, the last 7 days and the 7 before.</summary>
public sealed record FanStats(long Members, long MembersWeek, long MembersPrevWeek, long Follows, long FollowsWeek, long FollowsPrevWeek);

/// <summary>One UTC day of the dashboard trend.</summary>
public sealed record DailyStat(DateOnly Day, long Signups, long Follows, long Views);

public sealed record TopArticle(long NewsId, string SiteName, string? Title, long Views);

public sealed record ArticleGap(long NewsId, string SiteName, string? Title, bool MissingImage, IReadOnlyList<string> MissingLangs);

/// <summary>The newest live articles with a gap, and how many live articles have each gap.</summary>
public sealed record ArticleGaps(IReadOnlyList<ArticleGap> Items, long NoImageTotal, long UntranslatedTotal);

/// <summary>A published event in the coming days. Years is set for anniversaries of historical events.</summary>
public sealed record UpcomingEvent(long EventId, string Kind, string SiteName, string? Title, DateOnly OnDate, int? Years);

/// <summary>Counts article page views, one counter per article per day (nothing about the visitor).</summary>
public interface IArticleViews
{
    Task AddAsync(long newsId, DateOnly day, CancellationToken ct = default);
}

/// <summary>Event categories, as the current kreyolmusic.com editor names them.</summary>
public static class EventKinds
{
    public const string Concert = "event";
    public const string Historical = "historical";
    public const string Show = "show";
    public const string Cultural = "cultural";
    public static readonly IReadOnlyList<string> All = [Concert, Historical, Show, Cultural];
    public static bool IsValid(string? k) => k is not null && All.Contains(k);
    public static string Label(string? k) => k switch
    {
        Concert => "Concert",
        Historical => "Historical",
        Show => "Podcast / show",
        Cultural => "Cultural event",
        _ => k ?? "Event",
    };
}

/// <summary>Filters for the Events list. Null means no filter; SiteId 0 is "General".</summary>
public sealed record AdminEventQuery(string? State = null, int? SiteId = null, string? Kind = null, string? Search = null,
    DateOnly? From = null, DateOnly? To = null, int Page = 1, int PageSize = 25, string? Flag = null, DateOnly? Today = null);

/// <summary>Dashboard flags that pick events needing attention; each one is a filter on /admin/events.</summary>
public static class EventFlags
{
    public const string Stale = "stale", NoImage = "no_image", NoLink = "no_link", Anniversary = "anniversary";
    public static readonly IReadOnlyList<string> All = [Stale, Anniversary, NoImage, NoLink];
    public static bool IsValid(string? flag) => flag is not null && All.Contains(flag);
    public static string Label(string flag) => flag switch
    {
        Stale => "Past events still awaiting review",
        Anniversary => "Anniversaries in the next 30 days awaiting review",
        NoImage => "No image",
        NoLink => "No ticket or info link",
        _ => flag,
    };
}

public sealed record EventHealth(long Stale, long NoImage, long NoLink, long Anniversary,
    long? HeroId, string? HeroTitle, DateOnly? HeroDate, long? NextHeroId, string? NextHeroTitle, DateOnly? NextHeroDate);

public sealed record CultureUpcoming(int SiteId, string SiteName, long Upcoming);

public sealed record AdminEvent(long EventId, int SiteId, string SiteName, string Kind, string? ShowTitle, string? Title,
    string? OriginalLang, IReadOnlyList<string> Langs, DateOnly? Start, DateOnly? End, DateOnly? HeroDate, string State,
    string? AuthorName, DateTimeOffset? CreatedAt, string? MediaUrl);

public sealed record AdminEventPage(IReadOnlyList<AdminEvent> Items, long Total, int Page, int PageSize)
{
    public int PageCount => (int)Math.Max(1, (Total + PageSize - 1) / PageSize);
}

public sealed record ShowOption(int ShowId, int SiteId, string Title);

/// <summary>An event as the editor shows it, with its text in one language.</summary>
public sealed record AdminEventDraft(long EventId, int SiteId, string Kind, int? ShowId, string State, DateOnly? Start,
    DateOnly? End, DateOnly? HeroDate, string? MediaUrl, string? ActionUrl, string? XUrl, string? InstagramUrl,
    string? FacebookUrl, string? TiktokUrl, string? AuthorName, DateTimeOffset? CreatedAt, string? Lang, string? Title,
    string? Summary, string? Body, string? ActionText, string? OriginalLang, IReadOnlyList<string> Langs,
    DateOnly? HeroEnd)
{
    public Content.EventPlace? Place { get; init; }
}

/// <summary>What the event editor saves. Action: publish, review, offline or keep (see ArticleActions).</summary>
public sealed record EventForm
{
    public int SiteId { get; init; }
    public string Kind { get; init; } = EventKinds.Concert;
    public int? ShowId { get; init; }

    /// <summary>Optional here, unlike in the fan's form. PlaceIncomplete: something was typed, but not both a city and a country.</summary>
    public Content.EventPlace? Place { get; init; }
    public bool PlaceIncomplete { get; init; }
    public DateOnly? Start { get; init; }
    public DateOnly? End { get; init; }
    public DateOnly? HeroDate { get; init; }

    /// <summary>The last day on the home page. Null: HeroDate only.</summary>
    public DateOnly? HeroEnd { get; init; }
    public string Lang { get; init; } = "en";
    public string? Title { get; init; }
    public string? Summary { get; init; }
    public string? Body { get; init; }
    public string? ActionText { get; init; }
    public string? ActionUrl { get; init; }
    public string? XUrl { get; init; }
    public string? InstagramUrl { get; init; }
    public string? FacebookUrl { get; init; }
    public string? TiktokUrl { get; init; }
    public string Action { get; init; } = ArticleActions.Keep;
    public bool RefreshTranslations { get; init; }
    public bool RemoveImage { get; init; }
    public byte[]? Image { get; init; }
}
