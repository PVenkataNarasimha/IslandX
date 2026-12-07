using System.Globalization;

namespace IslandX.Core;

/// <summary>How the open island shows the time: as Windows does, or always 12- or 24-hour.</summary>
public enum ClockFormat { Windows, TwelveHour, TwentyFourHour }

public static class Clock
{
    public static string Time(DateTime now, ClockFormat format, CultureInfo culture) => format switch
    {
        // Some cultures have no AM/PM words: fall back to the English ones rather than an ambiguous "3:05".
        ClockFormat.TwelveHour => now.ToString("h:mm", culture) + " " +
            (now.Hour < 12 ? Or(culture.DateTimeFormat.AMDesignator, "AM") : Or(culture.DateTimeFormat.PMDesignator, "PM")),
        ClockFormat.TwentyFourHour => now.ToString("HH:mm", culture),
        _ => now.ToString("t", culture),
    };

    /// <summary>"9:55 PM" -> ("9:55", "PM"); "上午 9:55" -> ("9:55", "上午"); "21:55" -> ("21:55", "").</summary>
    public static (string Digits, string Suffix) Split(string time)
    {
        int first = time.IndexOfAny("0123456789".ToCharArray()), last = time.LastIndexOfAny("0123456789".ToCharArray());
        if (first < 0)
        {
            return (time, "");
        }
        string around = (time[..first] + " " + time[(last + 1)..]).Trim();
        return (time[first..(last + 1)], around);
    }

    static string Or(string value, string fallback) => string.IsNullOrEmpty(value) ? fallback : value;
}
