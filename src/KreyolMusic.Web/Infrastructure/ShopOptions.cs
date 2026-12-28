namespace KreyolMusic.Web.Infrastructure;

/// <summary>Kreyol Music's own merch store (Ecwid), linked from the home page.</summary>
public sealed class ShopOptions
{
    public const string Section = "Shop";
    /// <summary>The Ecwid store shown on /{lang}/store (its public store id, as in Ecwid's embed code).</summary>
    public long EcwidStoreId { get; set; } = 110307012;
}
