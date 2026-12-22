using System.Globalization;
using System.Resources;

namespace KreyolMusic.Web.Infrastructure;

/// <summary>Interface labels, read from the resource files in <c>Resources/</c>: <c>UiText.resx</c> is
/// English (the default), and <c>UiText.{lang}.resx</c> holds each other language. A label that is
/// missing or empty in a language shows the English one. Kreyòl wording must follow the project's
/// orthography conventions, so it is written by people, not machine-generated.</summary>
public static class UiText
{
    private static readonly ResourceManager Resources =
        new("KreyolMusic.Web.Resources.UiText", typeof(UiText).Assembly);

    public static string Get(string lang, string key)
    {
        if (lang != "en")
        {
            var translated = Resources.GetString(key, Culture(lang));
            if (!string.IsNullOrEmpty(translated)) return translated;
        }
        return Resources.GetString(key, CultureInfo.InvariantCulture) ?? key;
    }

    public static string Format(string lang, string key, params object[] args) => string.Format(Get(lang, key), args);

    private static CultureInfo Culture(string lang)
    {
        try { return CultureInfo.GetCultureInfo(lang); }
        catch (CultureNotFoundException) { return CultureInfo.InvariantCulture; }
    }
}
