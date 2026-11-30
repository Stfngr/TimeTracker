using TimeTracker.Core;
using Xunit;

namespace TimeTracker.Tests;

public sealed class ReportPeriodTests
{
    [Fact]
    public void MonthUsesFullPastMonthsAndCapsCurrentMonthAtToday()
    {
        var today = new DateOnly(2028, 3, 12);
        Assert.Equal(new ReportPeriod(new DateOnly(2028, 2, 1), new DateOnly(2028, 2, 29)), ReportPeriod.ForMonth(2028, 2, today));
        Assert.Equal(new ReportPeriod(new DateOnly(2028, 3, 1), today), ReportPeriod.ForMonth(2028, 3, today));
        Assert.Null(ReportPeriod.ForMonth(2028, 4, today));
    }

    [Fact]
    public void LaterExportsDoNotSkipEarlierGaps()
    {
        var exports = new[] { Export(6, 8, 10), Export(1, 3, 9) };
        Assert.Equal(new ReportPeriod(Day(4), Day(10)), ReportPeriod.Outstanding(Day(1), Day(10), exports));
        Assert.Equal(new ReportPeriod(Day(9), Day(10)), ReportPeriod.Outstanding(Day(1), Day(10), [.. exports, Export(3, 5, 8)]));
    }

    [Fact]
    public void SameDaySnapshotDoesNotConfirmItsFinalDayEvenAfterMidnight()
    {
        var provisional = Export(1, 8, 8);
        Assert.Equal(new ReportPeriod(Day(8), Day(8)), ReportPeriod.Outstanding(Day(1), Day(8), [provisional]));
        Assert.Equal(new ReportPeriod(Day(8), Day(9)), ReportPeriod.Outstanding(Day(1), Day(9), [provisional]));
        Assert.Equal(new ReportPeriod(Day(9), Day(9)), ReportPeriod.Outstanding(Day(1), Day(9), [provisional, Export(8, 8, 9)]));
    }

    [Fact]
    public void FirstExportStartsWithTheFirstRecordedDay()
    {
        Assert.Equal(new ReportPeriod(Day(2), Day(10)), ReportPeriod.Outstanding(Day(2), Day(10), []));
        Assert.Equal(new ReportPeriod(Day(10), Day(10)), ReportPeriod.Outstanding(Day(10), Day(10), []));
    }

    [Fact]
    public void RunningTimerShowsCompletedMinutesAndStoppedTimerRoundsAtThirtySeconds()
    {
        Assert.Equal("00:12", WorkCalendar.Live(TimeSpan.FromSeconds(12 * 60 + 59)));
        Assert.Equal("00:12", WorkCalendar.HoursMinutes(TimeSpan.FromSeconds(12 * 60 + 29)));
        Assert.Equal("00:13", WorkCalendar.HoursMinutes(TimeSpan.FromSeconds(12 * 60 + 30)));
        Assert.Equal("25:01", WorkCalendar.Live(TimeSpan.FromMinutes(1501)));
    }

    private static DateOnly Day(int day) => new(2026, 5, day);

    private static ReportExport Export(int from, int through, int snapshotDay) => new(
        new ReportPeriod(Day(from), Day(through)),
        new DateTimeOffset(Day(snapshotDay).ToDateTime(new TimeOnly(17, 0)), TimeSpan.Zero),
        Day(snapshotDay));
}
