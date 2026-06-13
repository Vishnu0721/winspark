using System.Text.RegularExpressions;

namespace WinSpark.Domain.Utilities;

/// <summary>Parses WhatsApp on-screen display times (e.g. "7pm", "12:04 pm") for same-day ordering.</summary>
public static class WhatsAppDisplayTimeParser
{
    private static readonly Regex DisplayTimeRegex = new(
        @"\b(\d{1,2})(?::(\d{2}))?\s*(am|pm)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static bool TryParse(string? text, out int minutesSinceMidnight)
    {
        minutesSinceMidnight = 0;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var match = DisplayTimeRegex.Match(text.Trim());
        if (!match.Success)
            return false;

        if (!int.TryParse(match.Groups[1].Value, out var hour))
            return false;

        var minute = match.Groups[2].Success && int.TryParse(match.Groups[2].Value, out var m) ? m : 0;
        var meridiem = match.Groups[3].Value.ToLowerInvariant();

        if (hour is < 1 or > 12 || minute is < 0 or > 59)
            return false;

        if (meridiem == "pm" && hour < 12)
            hour += 12;
        else if (meridiem == "am" && hour == 12)
            hour = 0;

        minutesSinceMidnight = hour * 60 + minute;
        return true;
    }

    /// <summary>
    /// True when incoming should be processed. Equal same-minute stamps still proceed — WhatsApp
    /// often shows identical times for back-to-back messages.
    /// </summary>
    public static bool IsIncomingNewerThanOutgoing(string? incomingDisplayTime, string? outgoingDisplayTime)
    {
        if (string.IsNullOrWhiteSpace(incomingDisplayTime) || string.IsNullOrWhiteSpace(outgoingDisplayTime))
            return true;

        if (!TryParse(incomingDisplayTime, out var incomingMinutes))
            return true;

        if (!TryParse(outgoingDisplayTime, out var outgoingMinutes))
            return true;

        return incomingMinutes >= outgoingMinutes;
    }
}
