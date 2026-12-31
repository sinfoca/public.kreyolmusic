namespace KreyolMusic.Web.Infrastructure;

/// <summary>The way back to Music from the pages in its menu: Music, the pages in between (Trail), then this page (Here).</summary>
public sealed record MusicCrumbs(string Lang, string Here, params (string Title, string Url)[] Trail);
