namespace KreyolMusic.Web.Infrastructure;

/// <summary>Kreyol Music's own merch store (Ecwid), linked from the home page.</summary>
public sealed class ShopOptions
{
    public const string Section = "Shop";
    public string Url { get; set; } = "https://kreyolmusic.com/store";
}
