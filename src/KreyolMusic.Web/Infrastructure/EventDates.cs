using System.Globalization;

namespace KreyolMusic.Web.Infrastructure;

public static class EventDates
{
    /// <summary>"16 Dec 2026", or "16 – 17 Dec 2026" for a range, in the page language.</summary>
    public static string Format(DateOnly start, DateOnly? end, string lang, bool longMonth = false)
    {
        var c = CultureInfo.GetCultureInfo(lang);
        var full = longMonth ? "d MMMM yyyy" : "d MMM yyyy";
        if (end is not { } e || e <= start) return start.ToString(full, c);
        if (e.Year != start.Year) return $"{start.ToString(full, c)} – {e.ToString(full, c)}";
        if (e.Month != start.Month) return $"{start.ToString(longMonth ? "d MMMM" : "d MMM", c)} – {e.ToString(full, c)}";
        return $"{start.Day} – {e.ToString(full, c)}";
    }

    /// <summary>Month and day only, e.g. "22 December".</summary>
    public static string DayMonth(DateOnly d, string lang) => d.ToString("d MMMM", CultureInfo.GetCultureInfo(lang));

    private static readonly string[] KreyolMonths =
        ["janvye", "fevriye", "mas", "avril", "me", "jen", "jiyè", "out", "septanm", "oktòb", "novanm", "desanm"];

    /// <summary>Month name, after the day when there is one: "24 December". .NET has no Kreyòl month names (it gives French ones).</summary>
    public static string MonthAndDay(int month, int? day, string lang)
    {
        if (lang == "ht") return day is null ? KreyolMonths[month - 1] : $"{day} {KreyolMonths[month - 1]}";
        var c = CultureInfo.GetCultureInfo(lang);
        return day is { } d
            ? new DateOnly(2000, month, d).ToString(lang is "zh" or "ja" ? "M月d日" : "d MMMM", c)
            : c.DateTimeFormat.GetMonthName(month);
    }

    /// <summary>"Dec", for the small calendar page beside an event.</summary>
    public static string ShortMonth(DateOnly d, string lang)
    {
        if (lang == "ht") return KreyolMonths[d.Month - 1] is { Length: > 4 } name ? name[..3] : KreyolMonths[d.Month - 1];
        return d.ToString("MMM", CultureInfo.GetCultureInfo(lang)).TrimEnd('.');
    }
}
