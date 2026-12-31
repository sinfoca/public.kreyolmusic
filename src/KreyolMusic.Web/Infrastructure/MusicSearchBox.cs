namespace KreyolMusic.Web.Infrastructure;

/// <summary>The music search box with suggestions while typing. labelId 0 = every label.</summary>
public sealed record MusicSearchBox(string Lang, string Action, string Placeholder, string? Query = null, int LabelId = 0);
