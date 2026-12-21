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
}
