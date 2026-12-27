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
        News => "News",
        Community => "Community",
        Business => "Business",
        _ => section,
    };

    /// <summary>The sections managed on the current kreyolmusic.com admin for now, with their page there.</summary>
    public static string? LegacyPath(string section) => section switch
    {
        Music => "/admin/music",
        Artists => "/admin/artists",
        Events => "/admin/events",
        News => "/admin/review",
        _ => null,
    };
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

public enum AdminSignIn { Ok, WrongPassword, Locked, NotAdmin, Unavailable }
