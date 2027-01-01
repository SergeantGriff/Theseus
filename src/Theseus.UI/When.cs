using System.Globalization;

namespace Theseus.UI;

/// <summary>Dates, times and amounts the way people say them.</summary>
internal static class When
{
    /// <summary>Only the tests and the pictures change it.</summary>
    public static Func<DateTime> Now { get; set; } = () => DateTime.Now;

    private static readonly CultureInfo Words = CultureInfo.GetCultureInfo("en-US");

    private static DateTime Here(DateTime utc) => utc.Kind == DateTimeKind.Local ? utc : DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime();

    public static string Time(DateTime utc) => Here(utc).ToString("t", CultureInfo.CurrentCulture);

    /// <summary>"Today", "Yesterday" or "December 27".</summary>
    public static string Day(DateTime utc)
    {
        var day = Here(utc);
        int ago = (Now().Date - day.Date).Days;
        return ago == 0 ? "Today" : ago == 1 ? "Yesterday" : day.ToString(day.Year == Now().Year || ago is > 0 and < 300 ? "MMMM d" : "MMMM d, yyyy", Words);
    }

    public static string DayAndTime(DateTime utc) => $"{Day(utc)}, {Time(utc)}";

    /// <summary>In the middle of a sentence: "today", "yesterday" or "December 27".</summary>
    public static string On(DateTime utc) => Day(utc) is "Today" or "Yesterday" ? Day(utc).ToLowerInvariant() : Day(utc);

    public static string Ago(DateTime utc)
    {
        int days = (Now().Date - Here(utc).Date).Days;
        return days <= 0 ? "today" : days == 1 ? "yesterday" : $"{days} days ago";
    }

    /// <summary>"Sunday", or a date when that's more than a week away.</summary>
    public static string Next(DateTime utc)
    {
        var day = Here(utc);
        int left = (day.Date - Now().Date).Days;
        return left <= 0 ? "today" : left == 1 ? "tomorrow" : left < 7 ? day.ToString("dddd", Words) : day.ToString("MMMM d", Words);
    }

    public static string About(int seconds) => seconds < 50 ? $"About {Math.Max(5, (int)Math.Ceiling(seconds / 5.0) * 5)} seconds" : seconds < 90 ? "About 1 minute" : seconds < 5400 ? $"About {Math.Round(seconds / 60.0)} minutes" : $"About {Math.Round(seconds / 3600.0)} hours";

    public static string Many(int n, string one, string? more = null) => $"{n.ToString(CultureInfo.InvariantCulture)} {(n == 1 ? one : more ?? one + "s")}";
}
