using Microsoft.Data.Sqlite;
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
    public void OpenSessionResumesAfterReopeningAcrossMidnightAndCanEndAtAnEarlierTime()
    {
        var store = Open();
        var session = store.Start(At(23));
        store.SaveOpenNote(session.Id, "Gespeicherter Entwurf");
        var snapshot = At(13).AddDays(1);
        var nextDay = Day.AddDays(1);

        var reopened = Open();
        var resumed = Assert.IsType<WorkSession>(reopened.OpenSession());
        Assert.Equal(session with { Note = "Gespeicherter Entwurf" }, resumed);
        Assert.True(resumed.RequiresEndConfirmation(snapshot));
        var sessions = reopened.Sessions(At(0), At(0).AddDays(2));
        Assert.Equal(TimeSpan.FromHours(1), _utc.Total(Day, sessions, snapshot, resumed.Id));
        Assert.Equal(TimeSpan.FromHours(13), _utc.Total(nextDay, sessions, snapshot, resumed.Id));
        Assert.Equal(TimeSpan.Zero, _utc.Total(nextDay, sessions, snapshot, null));

        var actualEnd = At(23, 30);
        reopened.Stop(resumed, actualEnd, resumed.Note);
        var persisted = Open();
        Assert.Null(persisted.OpenSession());
        Assert.Equal(resumed with { End = actualEnd }, Assert.Single(persisted.Sessions(At(0), At(0).AddDays(2))));
        Assert.Empty(persisted.Sessions(At(0).AddDays(1), At(0).AddDays(2)));
    }

    [Theory]
    [InlineData(43199, false)]
    [InlineData(43200, false)]
    [InlineData(43201, true)]
    public void EndConfirmationIsRequiredOnlyAfterTwelveHours(int elapsedSeconds, bool expected)
    {
        var start = At(8);
        var now = start.AddSeconds(elapsedSeconds);
        var session = new WorkSession(1, start, null);
        Assert.Equal(expected, session.RequiresEndConfirmation(now));
        Assert.False((session with { End = now }).RequiresEndConfirmation(now));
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
    public void CsvOptionallyExportsBlockNotesWithTimesAndLegacyNotesSeparately()
    {
        var store = Open();
        store.Save(null, At(8), At(9), "Erster Block; \"Fokus\"\nZweite Zeile");
        AddLegacyNote(Day, "=1+1; frühere Tagesnotiz");
        var running = store.Start(At(10));
        store.SaveOpenNote(running.Id, "Entwurf");
        var sessions = store.Sessions(At(0), At(0).AddDays(1));
        var legacyNotes = store.LegacyNotes(Day, Day);
        var report = Path.Combine(_folder, "report.csv");

        CsvReport.Write(report, Day, Day, false, _utc, sessions, legacyNotes, At(16, 45), running.Id);
        var timesOnly = File.ReadAllText(report);
        Assert.Contains("2026-11-30;07:45;7,75", timesOnly);
        Assert.DoesNotContain("Notiz", timesOnly);
        Assert.DoesNotContain("Fokus", timesOnly);

        CsvReport.Write(report, Day, Day, true, _utc, sessions, legacyNotes, At(16, 45), running.Id);
        var included = File.ReadAllText(report);
        Assert.Contains(";Arbeitsblock-Notizen;Alte Tagesnotiz", included);
        Assert.Contains(";\"08:00–09:00: Erster Block; \"\"Fokus\"\"\nZweite Zeile\n10:00 (läuft): Entwurf\";\"'=1+1; frühere Tagesnotiz\"", included);
        Assert.Null(store.OpenSession()!.End);
    }

    [Fact]
    public void CsvListsAnOvernightNoteOnceOnTheStartDay()
    {
        var report = Path.Combine(_folder, "overnight.csv");
        var next = Day.AddDays(1);
        var end = At(1).AddDays(1);
        var session = new WorkSession(1, At(23), end, "Nachtschicht");
        CsvReport.Write(report, Day, next, true, _utc, [session], new Dictionary<DateOnly, string>(), end, null);

        var lines = File.ReadAllLines(report);
        Assert.Contains("23:00–01.12.2026 01:00: Nachtschicht", lines[1]);
        Assert.DoesNotContain("Nachtschicht", lines[2]);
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
    public void NotesBelongToIndividualBlocksAndRejectedEditsDoNotChangeThem()
    {
        var store = Open();
        store.Save(null, At(8), At(9), "Notiz aus dem Nachtrag");
        var running = store.Start(At(10));
        store.SaveOpenNote(running.Id, "Entwurf");
        Assert.Equal("Entwurf", Open().OpenSession()!.Note);
        Assert.Throws<ArgumentException>(() => store.Stop(running, At(10), "Entwurf"));
        Assert.Equal("Entwurf", store.OpenSession()!.Note);
        store.Stop(running, At(11), "Zweiter Arbeitsblock");
        Assert.Throws<InvalidOperationException>(() => store.SaveOpenNote(running.Id, "Nicht mehr offen"));

        var reopened = Open();
        var blocks = reopened.Sessions(At(0), At(0).AddDays(1));
        Assert.Equal(new[] { "Notiz aus dem Nachtrag", "Zweiter Arbeitsblock" }, blocks.Select(block => block.Note));
        var first = blocks[0];
        Assert.Throws<ArgumentException>(() => reopened.Save(first.Id, At(8), At(10, 30), "Darf nicht gespeichert werden"));
        Assert.Equal(first, reopened.Sessions(At(0), At(0).AddDays(1))[0]);
        reopened.Save(first.Id, first.Start, first.End!.Value, "");
        Assert.Equal(new[] { "", "Zweiter Arbeitsblock" }, reopened.Sessions(At(0), At(0).AddDays(1)).Select(block => block.Note));
    }

    [Fact]
    public void MigratingAnOlderDatabasePreservesExistingTimesAndDailyNotes()
    {
        using (var db = OpenFixtureConnection())
        {
            using var command = db.CreateCommand();
            command.CommandText = """
                CREATE TABLE sessions (id INTEGER PRIMARY KEY, start_utc INTEGER NOT NULL, end_utc INTEGER,
                    CHECK (end_utc IS NULL OR end_utc > start_utc));
                CREATE TABLE daily_notes (day TEXT PRIMARY KEY, note TEXT NOT NULL);
                INSERT INTO sessions VALUES (7, $start, $end);
                INSERT INTO daily_notes VALUES ('2026-11-30', 'Notiz aus v1.1.0');
                """;
            command.Parameters.AddWithValue("$start", At(8).ToUnixTimeSeconds());
            command.Parameters.AddWithValue("$end", At(9).ToUnixTimeSeconds());
            command.ExecuteNonQuery();
        }

        var store = Open();
        Assert.Equal(new WorkSession(7, At(8), At(9)), Assert.Single(store.Sessions(At(0), At(0).AddDays(1))));
        Assert.Equal("Notiz aus v1.1.0", store.LegacyNotes(Day, Day)[Day]);
        store.Save(7, At(8), At(9), "Neue Blocknotiz");
        var reopened = Open();
        Assert.Equal("Neue Blocknotiz", Assert.Single(reopened.Sessions(At(0), At(0).AddDays(1))).Note);
        Assert.Equal("Notiz aus v1.1.0", reopened.LegacyNotes(Day, Day)[Day]);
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
    public void DailyWorkTargetDefaultsToUnsetAndCanBeSavedChangedAndCleared()
    {
        var store = Open();
        Assert.Null(store.GetDailyWorkTarget());
        Assert.True(DailyWorkTarget.TryParse("7,75", out var target));
        store.SetDailyWorkTarget(target);
        var reopened = Open();
        Assert.Equal(target, reopened.GetDailyWorkTarget());

        Assert.True(DailyWorkTarget.TryParse("8", out var updated));
        reopened.SetDailyWorkTarget(updated);
        Assert.Equal(updated, Open().GetDailyWorkTarget());

        reopened.SetDailyWorkTarget(null);
        Assert.Null(Open().GetDailyWorkTarget());
    }

    [Fact]
    public void ExportHistoryAndFirstRecordedDaySurviveReopeningTheDatabase()
    {
        var store = Open();
        Assert.Empty(store.ReportExports());
        Assert.Null(store.FirstRecordedDay(_utc));
        store.Save(null, At(8), At(9));
        AddLegacyNote(Day.AddDays(-2), "Früherer Eintrag");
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
        store.Save(null, At(8), At(9), "Notiz zum Arbeitsblock");
        AddLegacyNote(Day, "Frühere Tagesnotiz");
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
        Assert.Empty(empty.LegacyNotes(Day, Day));
        Assert.Empty(empty.ReportExports());
        Assert.False(empty.DarkModeEnabled());
    }

    [Fact]
    public void DeleteDatabaseDoesNotRemoveAnInUseDatabase()
    {
        var store = Open();
        store.Save(null, At(8), At(9), "Unverändert");
        var path = Path.Combine(_folder, "test.sqlite");
        using (var db = OpenFixtureConnection())
        {
            using var transaction = db.BeginTransaction();
            Assert.Throws<SqliteException>(() => store.DeleteDatabase());
        }
        Assert.True(File.Exists(path));
        Assert.Equal("Unverändert", Assert.Single(store.Sessions(At(0), At(0).AddDays(1))).Note);
    }

    private SqliteConnection OpenFixtureConnection()
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Combine(_folder, "test.sqlite"), Pooling = false }.ToString());
        db.Open();
        return db;
    }

    private void AddLegacyNote(DateOnly day, string note)
    {
        using var db = OpenFixtureConnection();
        using var command = db.CreateCommand();
        command.CommandText = "INSERT INTO daily_notes (day, note) VALUES ($day, $note)";
        command.Parameters.AddWithValue("$day", day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$note", note);
        command.ExecuteNonQuery();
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
