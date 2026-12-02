using System.Globalization;

namespace TimeTracker.Core;

public sealed record WorkSession(long Id, DateTimeOffset Start, DateTimeOffset? End, string Note = "")
{
    public bool RequiresEndConfirmation(DateTimeOffset now) => End is null && now - Start > TimeSpan.FromHours(12);
}

public sealed class WorkCalendar(TimeZoneInfo zone)
{
    public DateOnly DayOf(DateTimeOffset time) => DateOnly.FromDateTime(Local(time).DateTime);

    public DateTimeOffset Local(DateTimeOffset time) => TimeZoneInfo.ConvertTime(time, zone);

    public DateTimeOffset StartOf(DateOnly day)
    {
        var wallTime = day.ToDateTime(TimeOnly.MinValue);
        while (zone.IsInvalidTime(wallTime))
            wallTime = wallTime.AddMinutes(1);

        var offset = zone.IsAmbiguousTime(wallTime)
            ? zone.GetAmbiguousTimeOffsets(wallTime).Max()
            : zone.GetUtcOffset(wallTime);
        return new DateTimeOffset(wallTime, offset);
    }

    public DateTimeOffset FromLocal(DateOnly day, TimeOnly time, DateTimeOffset? original = null)
    {
        var wallTime = day.ToDateTime(time);
        if (original is { } value && Local(value).DateTime == wallTime)
            return value;
        if (zone.IsInvalidTime(wallTime) || zone.IsAmbiguousTime(wallTime))
            throw new ArgumentException("Diese Uhrzeit ist wegen einer Zeitumstellung nicht eindeutig oder existiert nicht. Bitte wähle eine andere Uhrzeit.");
        return new DateTimeOffset(wallTime, zone.GetUtcOffset(wallTime));
    }

    public TimeSpan Total(DateOnly day, IEnumerable<WorkSession> sessions, DateTimeOffset now, long? runningId)
    {
        var from = StartOf(day);
        var until = StartOf(day.AddDays(1));
        var total = TimeSpan.Zero;
        foreach (var session in sessions)
        {
            var end = session.End ?? (session.Id == runningId ? now : session.Start);
            var clippedStart = session.Start > from ? session.Start : from;
            var clippedEnd = end < until ? end : until;
            if (clippedEnd > clippedStart)
                total += clippedEnd - clippedStart;
        }
        return total;
    }

    public static string HoursMinutes(TimeSpan duration) => FormatMinutes(
        (long)Math.Round(duration.TotalMinutes, MidpointRounding.AwayFromZero));

    public static string Live(TimeSpan duration) => FormatMinutes(duration.Ticks / TimeSpan.TicksPerMinute);

    private static string FormatMinutes(long minutes) => $"{minutes / 60:00}:{minutes % 60:00}";

    public static string IndustrialHours(TimeSpan duration) =>
        RoundedIndustrialHours(duration).ToString("0.00", CultureInfo.GetCultureInfo("de-DE"));

    public static string SignedIndustrialHours(TimeSpan duration) =>
        RoundedIndustrialHours(duration).ToString("+0.00;−0.00;0.00", CultureInfo.GetCultureInfo("de-DE"));

    private static decimal RoundedIndustrialHours(TimeSpan duration) =>
        Math.Round((decimal)duration.Ticks / TimeSpan.TicksPerHour, 2, MidpointRounding.AwayFromZero);
}
