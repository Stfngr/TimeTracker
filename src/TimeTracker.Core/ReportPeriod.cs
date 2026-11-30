namespace TimeTracker.Core;

public sealed record ReportPeriod(DateOnly From, DateOnly Through)
{
    public static ReportPeriod? ForMonth(int year, int month, DateOnly today)
    {
        var first = new DateOnly(year, month, 1);
        if (first > today)
            return null;
        var last = new DateOnly(year, month, DateTime.DaysInMonth(year, month));
        return new ReportPeriod(first, last > today ? today : last);
    }

    public static ReportPeriod Outstanding(DateOnly firstRecord, DateOnly today, IEnumerable<ReportExport> exports)
    {
        var next = firstRecord >= today ? today : firstRecord;
        foreach (var export in exports.OrderBy(item => item.Period.From))
        {
            if (export.Period.From > next || next == today)
                break;

            // A report taken during a day cannot cover any later work on that day.
            var confirmedThrough = Math.Min(export.Period.Through.DayNumber, export.SnapshotDay.DayNumber - 1);
            if (confirmedThrough >= next.DayNumber)
                next = DateOnly.FromDayNumber(Math.Min(confirmedThrough + 1, today.DayNumber));
        }
        return new ReportPeriod(next, today);
    }
}

public sealed record ReportExport(ReportPeriod Period, DateTimeOffset CreatedAt, DateOnly SnapshotDay);
