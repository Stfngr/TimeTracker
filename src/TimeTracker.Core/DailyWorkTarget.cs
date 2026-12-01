using System.Globalization;

namespace TimeTracker.Core;

public sealed record DailyWorkTarget
{
    private DailyWorkTarget(TimeSpan duration) => Duration = duration;

    public TimeSpan Duration { get; }

    public static bool TryParse(string? text, out DailyWorkTarget? target)
    {
        target = null;
        if (string.IsNullOrWhiteSpace(text))
            return true;

        var normalized = text.Trim().Replace(',', '.');
        var separator = normalized.IndexOf('.');
        if ((separator >= 0 && normalized.Length - separator - 1 > 2) ||
            !decimal.TryParse(normalized, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var hours) ||
            hours <= 0 || hours > 24)
            return false;

        target = new DailyWorkTarget(TimeSpan.FromTicks((long)(hours * TimeSpan.TicksPerHour)));
        return true;
    }

    public TimeSpan? BalanceFor(DateOnly day, TimeSpan worked) =>
        day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? null : worked - Duration;
}
