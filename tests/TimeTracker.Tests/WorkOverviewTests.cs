using PdfSharp.Pdf.IO;
using TimeTracker.Core;
using Xunit;

namespace TimeTracker.Tests;

public sealed class WorkOverviewTests
{
    private static readonly WorkCalendar Utc = new(TimeZoneInfo.Utc);

    [Fact]
    public void MonthUsesFullPastMonthsAndCapsCurrentMonthAtToday()
    {
        var today = new DateOnly(2028, 3, 12);
        Assert.Equal(new OverviewPeriod(new DateOnly(2028, 2, 1), new DateOnly(2028, 2, 29)),
            OverviewPeriod.For(OverviewFilter.Month, today.AddMonths(-1), today, null));
        Assert.Equal(new OverviewPeriod(new DateOnly(2028, 3, 1), today),
            OverviewPeriod.For(OverviewFilter.Month, today, today, null));
    }

    [Fact]
    public void WeekStartsOnMondayAndCanCrossTheYear()
    {
        var sunday = new DateOnly(2027, 1, 3);
        var monday = new DateOnly(2026, 12, 28);
        Assert.Equal(new OverviewPeriod(monday, sunday), OverviewPeriod.For(OverviewFilter.Week, sunday, sunday.AddDays(4), null));
        Assert.Equal(new OverviewPeriod(monday, sunday.AddDays(-2)),
            OverviewPeriod.For(OverviewFilter.Week, sunday.AddDays(-2), sunday.AddDays(-2), null));
    }

    [Fact]
    public void OverviewSplitsBlocksAtMidnightAndClipsAtFilterBoundary()
    {
        using var store = TimeStore.CreateInMemory();
        var monthStart = new DateOnly(2026, 12, 1);
        var midnight = Utc.StartOf(monthStart);
        var start = midnight.AddHours(-1);
        var end = midnight.AddHours(1.5);
        store.Save(null, start, end, "Nachtschicht");
        store.Save(null, midnight.AddHours(2), midnight.AddHours(3));

        var month = WorkOverview.Read(store, Utc, OverviewFilter.Month, monthStart, midnight.AddHours(4));
        var day = Assert.Single(month.Days);
        Assert.Equal(monthStart, day.Date);
        Assert.Equal(new OverviewBlock("00:00:00", "01:30:00", TimeSpan.FromMinutes(90), "Nachtschicht", false), day.Blocks[0]);
        Assert.EndsWith("2,50 Industriestunden", day.Heading);
        Assert.Equal("02:00:00", day.Blocks[1].Start);

        var all = WorkOverview.Read(store, Utc, OverviewFilter.All, monthStart, midnight.AddHours(4));
        Assert.Equal(monthStart.AddDays(-1), all.Period.From);
        Assert.Equal(new[] { monthStart, monthStart.AddDays(-1) }, all.Days.Select(entry => entry.Date));
        Assert.Equal(new OverviewBlock("23:00:00", "24:00:00", TimeSpan.FromHours(1), "Nachtschicht", false),
            Assert.Single(all.Days[1].Blocks));
    }

    [Fact]
    public void OpenBlockIsMarkedRunningOnlyOnTheSnapshotDay()
    {
        using var store = TimeStore.CreateInMemory();
        var midnight = Utc.StartOf(new DateOnly(2026, 12, 1));
        var session = store.Start(midnight.AddHours(-1));
        var now = midnight.AddMinutes(30);
        var overview = WorkOverview.Read(store, Utc, OverviewFilter.All, Utc.DayOf(now), now);

        Assert.Equal(now, overview.CapturedAt);
        Assert.True(overview.HasRunningBlock);
        Assert.Equal(new OverviewBlock("00:00:00", "Läuft", TimeSpan.FromMinutes(30), "", true), Assert.Single(overview.Days[0].Blocks));
        Assert.False(Assert.Single(overview.Days[1].Blocks).IsRunning);
        Assert.Equal(session, store.OpenSession());
    }

    [Fact]
    public void DayHeadingMatchesCalendarTotalAcrossDaylightSavingChange()
    {
        using var store = TimeStore.CreateInMemory();
        var calendar = new WorkCalendar(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"));
        var day = new DateOnly(2026, 3, 29);
        var from = calendar.StartOf(day);
        var until = calendar.StartOf(day.AddDays(1));
        store.Save(null, from, until);
        var overview = WorkOverview.Read(store, calendar, OverviewFilter.Week, day, until.AddMinutes(1));

        var row = Assert.Single(overview.Days);
        Assert.Equal(calendar.Total(day, store.Sessions(from, until), until, null), Assert.Single(row.Blocks).Duration);
        Assert.EndsWith("23,00 Industriestunden", row.Heading);
    }

    [Fact]
    public void PdfCanPaginateLongNotesAndOmitThemOnRequest()
    {
        if (!OperatingSystem.IsWindows())
            return; // The desktop export uses Windows' Arial font.

        using var store = TimeStore.CreateInMemory();
        var day = new DateOnly(2026, 12, 1);
        var start = Utc.StartOf(day);
        store.Save(null, start.AddHours(8), start.AddHours(9), string.Join('\n', Enumerable.Repeat("Grüße; ÄÖÜ — " + new string('W', 150), 40)));
        var overview = WorkOverview.Read(store, Utc, OverviewFilter.Month, day, start.AddHours(10));
        var path = Path.Combine(Path.GetTempPath(), $"TimeTracker-{Guid.NewGuid():N}.pdf");
        try
        {
            OverviewPdf.Write(path, overview, includeNotes: true);
            using (var document = PdfReader.Open(path, PdfDocumentOpenMode.Import))
            {
                Assert.Contains("Arbeitszeitübersicht", document.Info.Title);
                Assert.True(document.PageCount >= 3);
                for (var i = 0; i < document.PageCount; i++)
                    Assert.NotEmpty(document.Pages[i].Contents.CreateSingleContent().Stream!.Value);
            }

            OverviewPdf.Write(path, overview, includeNotes: false);
            using var times = PdfReader.Open(path, PdfDocumentOpenMode.Import);
            Assert.Equal(1, times.PageCount);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
