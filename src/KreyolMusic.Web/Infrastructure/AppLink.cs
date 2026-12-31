using KreyolMusic.Core.Radio;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>/app: one address for the radio app, for buttons and QR codes. It opens the store of the visitor's phone.</summary>
public static class AppLink
{
    public const string Path = "/app";

    /// <summary>The store for this browser, or null when it isn't a phone or tablet we have an app for.
    /// iPads that present themselves as a Mac can't be told apart, so they get the radio page.</summary>
    public static string? StoreFor(string? userAgent, RadioOptions radio)
    {
        var ua = userAgent ?? "";
        bool Has(string s) => ua.Contains(s, StringComparison.OrdinalIgnoreCase);
        if (Has("Windows Phone")) return null;
        if (Has("iPhone") || Has("iPad") || Has("iPod")) return radio.AppleAppUrl;
        return Has("Android") ? radio.GooglePlayUrl : null;
    }
}
