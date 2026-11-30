using TimeTracker.Core;
using Xunit;

namespace TimeTracker.Tests;

public sealed class TrackingTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("timetracker-test-").FullName;
    private readonly WorkCalendar _utc = new(TimeZoneInfo.Utc);
    private static readonly DateOnly Day = new(2026, 11, 30);

    [Fact]
    public void StartAndStopPersistAndAllowAnotherSessionAfterABreak()
    {
        var store = Open();
        var first = store.Start(At(8));
        var reopened = Open();
        Assert.Equal(first, reopened.OpenSession());
        Assert.Throws<ArgumentException>(() => reopened.Start(At(9)));
        reopened.Stop(first, At(10));
        var second = reopened.Start(At(11));
        reopened.Stop(second, At(13, 30));

        var persisted = Open();
        Assert.Null(persisted.OpenSession());
        var sessions = persisted.Sessions(At(0), At(0).AddDays(1));
        Assert.Equal(2, sessions.Count);
        Assert.Equal(TimeSpan.FromHours(4.5), _utc.Total(Day, sessions, At(14), null));
    }

    [Fact]
    public void ManualBlocksCanBeEditedOrDeletedButCannotOverlap()
    {
        var store = Open();
        store.Save(null, At(8), At(9));
        store.Save(null, At(9), At(10));
        Assert.Throws<ArgumentException>(() => store.Save(null, At(8, 30), At(9, 30)));
        Assert.Throws<ArgumentException>(() => store.Save(null, At(10), At(10)));
        var blocks = store.Sessions(At(0), At(0).AddDays(1));
        Assert.Throws<ArgumentException>(() => store.Save(blocks[0].Id, At(8), At(9, 30)));
        store.Save(blocks[0].Id, At(7), At(9));
        store.Delete(blocks[1].Id);
        Assert.Equal(At(7), Assert.Single(store.Sessions(At(0), At(0).AddDays(1))).Start);
    }

    [Fact]
    public void OpenSessionCountsOnlyIfItIsRunningAndCanBeRecovered()
    {
        var store = Open();
        var session = store.Start(At(23));
        var snapshot = At(1).AddDays(1);
        var nextDay = Day.AddDays(1);
        var sessions = store.Sessions(At(0), At(0).AddDays(2));
        Assert.Equal(TimeSpan.FromHours(1), _utc.Total(Day, sessions, snapshot, session.Id));
        Assert.Equal(TimeSpan.FromHours(1), _utc.Total(nextDay, sessions, snapshot, session.Id));
        Assert.Equal(TimeSpan.Zero, _utc.Total(nextDay, sessions, snapshot, null));

        Open().Save(session.Id, session.Start, At(23, 30));
        Assert.Null(store.OpenSession());
        Assert.Empty(store.Sessions(At(0).AddDays(1), At(0).AddDays(2)));
    }

    [Fact]
    public void DayBoundariesUseTheLocalTimeZoneAndTrackActualElapsedTime()
    {
        var berlin = new WorkCalendar(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"));
        var day = new DateOnly(2026, 3, 29);
        var start = berlin.StartOf(day);
        var end = berlin.StartOf(day.AddDays(1));
        var elapsed = berlin.Total(day, [new WorkSession(1, start.AddHours(-1), end.AddHours(1))], end, null);

        Assert.Equal(TimeSpan.FromHours(23), elapsed);
        Assert.Throws<ArgumentException>(() => berlin.FromLocal(day, new TimeOnly(2, 30)));
        Assert.Throws<ArgumentException>(() => berlin.FromLocal(new DateOnly(2026, 10, 25), new TimeOnly(2, 30)));
    }

    [Fact]
    public void NotesArePersistedIndependentlyAndAreOptionalInCsv()
    {
        var store = Open();
        const string note = "=1+1; \"Fokus\"\nZweite Zeile";
        store.SaveNote(Day.AddDays(-1), "Notiz ohne Arbeitsblock");
        store.SaveNote(Day, "Erster Entwurf");
        store.SaveNote(Day, note);
        var reopened = Open();
        var notes = reopened.Notes(Day.AddDays(-1), Day);
        Assert.Equal("Notiz ohne Arbeitsblock", notes[Day.AddDays(-1)]);
        Assert.Equal(note, notes[Day]);

        var running = reopened.Start(At(8));
        var report = Path.Combine(_folder, "report.csv");
        CsvReport.Write(report, Day, Day, false, _utc, [running], notes, At(15, 45), running.Id);
        Assert.Contains("2026-11-30;07:45;7,75", File.ReadAllText(report));
        Assert.DoesNotContain("Tagesnotiz", File.ReadAllText(report));
        Assert.DoesNotContain("Fokus", File.ReadAllText(report));

        CsvReport.Write(report, Day, Day, true, _utc, [running], notes, At(15, 45), running.Id);
        Assert.Contains(";\"'=1+1; \"\"Fokus\"\"\nZweite Zeile\"", File.ReadAllText(report));
        Assert.Equal(running, reopened.OpenSession());
        reopened.SaveNote(Day, "");
        Assert.Empty(reopened.Notes(Day, Day));
    }

    [Fact]
    public void RoundingHappensOnTheDayTotalRatherThanEachBlock()
    {
        var start = At(8);
        var end = start.AddSeconds(20);
        var total = _utc.Total(Day, [new WorkSession(1, start, end), new WorkSession(2, start.AddHours(1), end.AddHours(1))], At(10), null);
        Assert.Equal("00:01", WorkCalendar.HoursMinutes(total));
        Assert.Equal("0,01", WorkCalendar.IndustrialHours(total));
    }

    [Fact]
    public void SavingAManualBlockCanUpdateTheDailyNoteWithoutChangingItOnRejectedEdits()
    {
        var store = Open();
        store.SaveNote(Day, "Ursprüngliche Notiz");
        store.Save(null, At(8), At(9), new DailyNote(Day, "Notiz aus dem Nachtrag"));
        Assert.Throws<ArgumentException>(() => store.Save(null, At(8, 30), At(9, 30), new DailyNote(Day, "Darf nicht gespeichert werden")));

        var reopened = Open();
        Assert.Equal("Notiz aus dem Nachtrag", reopened.Notes(Day, Day)[Day]);
        var block = Assert.Single(reopened.Sessions(At(0), At(0).AddDays(1)));
        reopened.Save(block.Id, block.Start, block.End!.Value, new DailyNote(Day, ""));
        Assert.Empty(reopened.Notes(Day, Day));
    }

    [Fact]
    public void DarkModeDefaultsToOffAndPersistsInBothDirections()
    {
        var store = Open();
        Assert.False(store.DarkModeEnabled());
        store.SetDarkMode(true);
        var reopened = Open();
        Assert.True(reopened.DarkModeEnabled());
        reopened.SetDarkMode(false);
        Assert.False(Open().DarkModeEnabled());
    }

    [Fact]
    public void ExportHistoryAndFirstRecordedDaySurviveReopeningTheDatabase()
    {
        var store = Open();
        Assert.Empty(store.ReportExports());
        Assert.Null(store.FirstRecordedDay(_utc));
        store.Save(null, At(8), At(9));
        store.SaveNote(Day.AddDays(-2), "Früherer Eintrag");
        var first = new ReportExport(new ReportPeriod(Day.AddDays(-2), Day.AddDays(-1)), At(10), Day);
        var latest = new ReportExport(new ReportPeriod(Day, Day), At(10), Day);
        store.RecordReport(first);
        store.RecordReport(latest);

        var reopened = Open();
        Assert.Equal(Day.AddDays(-2), reopened.FirstRecordedDay(_utc));
        Assert.Equal(new[] { latest, first }, reopened.ReportExports());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeleteDatabaseRemovesOnlyTheDatabaseAndReopeningStartsEmpty(bool useWal)
    {
        var path = Path.Combine(_folder, "test.sqlite");
        var export = Path.Combine(_folder, "report.csv");
        var backup = Path.Combine(_folder, "backup.sqlite");
        var store = Open();
        if (useWal)
        {
            using var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=False");
            db.Open();
            using var mode = db.CreateCommand();
            mode.CommandText = "PRAGMA journal_mode = WAL";
            Assert.Equal("wal", mode.ExecuteScalar());
        }
        store.Save(null, At(8), At(9), new DailyNote(Day, "Tagesnotiz"));
        store.SetDarkMode(true);
        store.RecordReport(new ReportExport(new ReportPeriod(Day, Day), At(10), Day));
        File.WriteAllText(export, "CSV-Export");
        File.WriteAllText(backup, "Sicherung");

        store.DeleteDatabase();

        Assert.False(File.Exists(path));
        Assert.False(File.Exists(path + "-wal"));
        Assert.False(File.Exists(path + "-shm"));
        Assert.False(File.Exists(path + "-journal"));
        Assert.Equal("CSV-Export", File.ReadAllText(export));
        Assert.Equal("Sicherung", File.ReadAllText(backup));
        var empty = Open();
        Assert.Empty(empty.Sessions(At(0), At(0).AddDays(1)));
        Assert.Empty(empty.Notes(Day, Day));
        Assert.Empty(empty.ReportExports());
        Assert.False(empty.DarkModeEnabled());
    }

    [Fact]
    public void DeleteDatabaseDoesNotRemoveAnInUseDatabase()
    {
        var store = Open();
        store.SaveNote(Day, "Unverändert");
        var path = Path.Combine(_folder, "test.sqlite");
        using (var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=False"))
        {
            db.Open();
            using var transaction = db.BeginTransaction();
            Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() => store.DeleteDatabase());
        }
        Assert.True(File.Exists(path));
        Assert.Equal("Unverändert", store.Notes(Day, Day)[Day]);
    }

    private TimeStore Open() => new(Path.Combine(_folder, "test.sqlite"));
    private static DateTimeOffset At(int hour, int minute = 0) => new(Day.ToDateTime(new TimeOnly(hour, minute)), TimeSpan.Zero);

    public void Dispose()
    {
        using var pool = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(_folder, "test.sqlite"), DefaultTimeout = 2
        }.ToString());
        Microsoft.Data.Sqlite.SqliteConnection.ClearPool(pool);
        Directory.Delete(_folder, recursive: true);
    }
}
