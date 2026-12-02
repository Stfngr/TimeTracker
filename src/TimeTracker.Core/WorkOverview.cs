using System.Globalization;

namespace TimeTracker.Core;

public enum OverviewFilter { Month, Week, All }

public sealed record OverviewPeriod(DateOnly From, DateOnly Through)
{
    public static DateOnly Start(OverviewFilter filter, DateOnly day) => filter switch
    {
        OverviewFilter.Month => new DateOnly(day.Year, day.Month, 1),
        OverviewFilter.Week => day.AddDays(-Math.Min(day.DayNumber, ((int)day.DayOfWeek + 6) % 7)),
        _ => day,
    };

    public static OverviewPeriod For(OverviewFilter filter, DateOnly anchor, DateOnly today, DateOnly? firstRecordedDay)
    {
        var from = Start(filter, anchor > today ? today : anchor);
        var end = filter switch
        {
            OverviewFilter.Month => new DateOnly(from.Year, from.Month, DateTime.DaysInMonth(from.Year, from.Month)),
            OverviewFilter.Week => from.AddDays(Math.Min(6, DateOnly.MaxValue.DayNumber - from.DayNumber)),
            _ => today,
        };
        if (filter == OverviewFilter.All)
            from = firstRecordedDay is { } first && first <= today ? first : today;
        return new OverviewPeriod(from, end > today ? today : end);
    }
}

public sealed record OverviewBlock(string Start, string End, TimeSpan Duration, string Note, bool IsRunning)
{
    public string IndustrialHours => WorkCalendar.IndustrialHours(Duration);
}

public sealed record OverviewDay(DateOnly Date, IReadOnlyList<OverviewBlock> Blocks, string LegacyNote)
{
    public string Heading => $"{Date.ToString("dddd, dd.MM.yyyy", WorkOverview.German)} · {WorkCalendar.IndustrialHours(TimeSpan.FromTicks(Blocks.Sum(block => block.Duration.Ticks)))} Industriestunden";
}

public sealed record WorkOverview(OverviewPeriod Period, DateOnly Today, DateOnly? FirstRecordedDay,
    DateTimeOffset CapturedAt, IReadOnlyList<OverviewDay> Days)
{
    internal static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");
    public string DateRange => $"{Period.From:dd.MM.yyyy} – {Period.Through:dd.MM.yyyy}";
    public bool HasRunningBlock => Days.Any(day => day.Blocks.Any(block => block.IsRunning));

    public static WorkOverview Read(TimeStore store, WorkCalendar calendar, OverviewFilter filter, DateOnly anchor, DateTimeOffset now)
    {
        var today = calendar.DayOf(now);
        var first = store.FirstRecordedDay(calendar);
        var period = OverviewPeriod.For(filter, anchor, today, first);
        var from = calendar.StartOf(period.From);
        var until = calendar.StartOf(period.Through.AddDays(1));
        var blocksByDay = new Dictionary<DateOnly, List<OverviewBlock>>();
        foreach (var session in store.Sessions(from, until))
        {
            var open = session.End is null;
            var end = session.End ?? now;
            for (var start = session.Start < from ? from : session.Start; start < until;)
            {
                var day = calendar.DayOf(start);
                var boundary = calendar.StartOf(day.AddDays(1));
                var sliceEnd = end < boundary ? end : boundary;
                var running = open && day == today && sliceEnd == now;
                if (sliceEnd < start || (sliceEnd == start && !running))
                    break;

                if (!blocksByDay.TryGetValue(day, out var blocks))
                    blocksByDay.Add(day, blocks = []);
                var localEnd = calendar.Local(sliceEnd);
                var endText = running ? "Läuft" : calendar.DayOf(sliceEnd) == day ? localEnd.ToString("HH:mm:ss", German)
                    : localEnd.TimeOfDay == TimeSpan.Zero ? "24:00:00" : localEnd.ToString("dd.MM.yyyy HH:mm:ss", German);
                blocks.Add(new OverviewBlock(calendar.Local(start).ToString("HH:mm:ss", German), endText,
                    sliceEnd - start, session.Note, running));
                if (sliceEnd < boundary || (sliceEnd == end && !open))
                    break;
                start = boundary;
            }
        }

        var legacyNotes = store.LegacyNotes(period.From, period.Through);
        var days = blocksByDay.Keys.Union(legacyNotes.Where(note => !string.IsNullOrWhiteSpace(note.Value)).Select(note => note.Key))
            .OrderDescending()
            .Select(day => new OverviewDay(day, (IReadOnlyList<OverviewBlock>?)blocksByDay.GetValueOrDefault(day) ?? [],
                legacyNotes.GetValueOrDefault(day) ?? ""))
            .ToArray();
        return new WorkOverview(period, today, first, calendar.Local(now), days);
    }
}
