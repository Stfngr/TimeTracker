using System.Globalization;
using Microsoft.Data.Sqlite;

namespace TimeTracker.Core;

public sealed class TimeStore : IDisposable
{
    private readonly string _connectionString;
    private readonly string? _databasePath;
    private readonly SqliteConnection? _memoryAnchor;

    public TimeStore(string path)
    {
        _databasePath = Path.GetFullPath(path);
        _connectionString = new SqliteConnectionStringBuilder { DataSource = _databasePath, DefaultTimeout = 2 }.ToString();
        Initialize();
    }

    private TimeStore(SqliteConnectionStringBuilder options)
    {
        _connectionString = options.ToString();
        _memoryAnchor = Connect();
        try { Initialize(); }
        catch
        {
            _memoryAnchor.Dispose();
            throw;
        }
    }

    public static TimeStore CreateInMemory() => new(new SqliteConnectionStringBuilder
    {
        DataSource = Guid.NewGuid().ToString("N"),
        Mode = SqliteOpenMode.Memory,
        Cache = SqliteCacheMode.Shared,
        Pooling = false,
    });

    public void Dispose() => _memoryAnchor?.Dispose();

    private void Initialize()
    {
        using var db = Connect();
        using var tx = db.BeginTransaction();
        using var command = Command(db, tx, """
            CREATE TABLE IF NOT EXISTS sessions (
                id INTEGER PRIMARY KEY,
                start_utc INTEGER NOT NULL,
                end_utc INTEGER,
                note TEXT NOT NULL DEFAULT '',
                CHECK (end_utc IS NULL OR end_utc > start_utc)
            );
            CREATE UNIQUE INDEX IF NOT EXISTS single_open_session ON sessions ((1)) WHERE end_utc IS NULL;
            CREATE INDEX IF NOT EXISTS sessions_start ON sessions (start_utc);
            CREATE TABLE IF NOT EXISTS daily_notes (day TEXT PRIMARY KEY, note TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS app_settings (key TEXT PRIMARY KEY, value TEXT NOT NULL);
            """);
        command.ExecuteNonQuery();

        using var noteColumn = Command(db, tx, "SELECT 1 FROM pragma_table_info('sessions') WHERE name = 'note'");
        if (noteColumn.ExecuteScalar() is null)
        {
            using var migration = Command(db, tx, "ALTER TABLE sessions ADD COLUMN note TEXT NOT NULL DEFAULT ''");
            migration.ExecuteNonQuery();
        }
        tx.Commit();
    }

    public void DeleteDatabase()
    {
        if (_databasePath is null)
            throw new InvalidOperationException("Die Vorschau verwendet keine Datenbankdatei.");

        using (var pooled = new SqliteConnection(_connectionString))
            SqliteConnection.ClearPool(pooled);

        var maintenance = new SqliteConnectionStringBuilder(_connectionString)
        {
            Mode = SqliteOpenMode.ReadWrite,
            Pooling = false,
        };
        using (var db = new SqliteConnection(maintenance.ToString()))
        {
            db.Open();
            // Let SQLite resolve journals and consolidate any WAL instead of unlinking them separately.
            using var journal = Command(db, null, "PRAGMA journal_mode = DELETE");
            if (journal.ExecuteScalar() is not "delete")
                throw new IOException("Die Datenbank ist noch in Benutzung. Schließe andere Programme, die darauf zugreifen.");
            using var exclusive = Command(db, null, "BEGIN EXCLUSIVE; ROLLBACK;");
            exclusive.ExecuteNonQuery();
        }

        foreach (var suffix in new[] { "-journal", "-wal", "-shm" })
        {
            try { File.GetAttributes(_databasePath + suffix); }
            catch (FileNotFoundException) { continue; }
            throw new IOException("Eine SQLite-Begleitdatei ist noch vorhanden. Die Datenbank wurde nicht gelöscht.");
        }
        File.Delete(_databasePath);
    }

    public AppTheme GetTheme()
    {
        using var db = Connect();
        using var command = Command(db, null, """
            SELECT (SELECT value FROM app_settings WHERE key = 'theme'),
                   (SELECT value FROM app_settings WHERE key = 'dark_mode')
            """);
        using var reader = command.ExecuteReader();
        reader.Read();
        return reader.GetValue(0) switch
        {
            "light" => AppTheme.Light,
            "dark" => AppTheme.Dark,
            "noser" => AppTheme.Noser,
            "08eins" => AppTheme.ZeroEightEins,
            _ => reader.GetValue(1) is "1" ? AppTheme.Dark : AppTheme.Light,
        };
    }

    public void SetTheme(AppTheme theme)
    {
        var value = theme switch
        {
            AppTheme.Light => "light",
            AppTheme.Dark => "dark",
            AppTheme.Noser => "noser",
            AppTheme.ZeroEightEins => "08eins",
            _ => throw new ArgumentOutOfRangeException(nameof(theme)),
        };
        using var db = Connect();
        using var command = Command(db, null, """
            INSERT INTO app_settings (key, value) VALUES ('theme', $value)
            ON CONFLICT (key) DO UPDATE SET value = excluded.value
            """, ("$value", value));
        command.ExecuteNonQuery();
    }

    public Version? GetGuidedTourVersion()
    {
        using var db = Connect();
        using var command = Command(db, null, "SELECT value FROM app_settings WHERE key = 'guided_tour_version'");
        return Version.TryParse(command.ExecuteScalar() as string, out var version) ? version : null;
    }

    public void SetGuidedTourVersion(Version version)
    {
        using var db = Connect();
        using var command = Command(db, null, """
            INSERT INTO app_settings (key, value) VALUES ('guided_tour_version', $value)
            ON CONFLICT (key) DO UPDATE SET value = excluded.value
            """, ("$value", version.ToString()));
        command.ExecuteNonQuery();
    }

    internal ReleaseCheckState ReadReleaseCheck()
    {
        using var db = Connect();
        using var command = Command(db, null, """
            SELECT (SELECT value FROM app_settings WHERE key = 'release_last_attempt'),
                   (SELECT value FROM app_settings WHERE key = 'release_latest_version')
            """);
        using var reader = command.ExecuteReader();
        reader.Read();
        DateTimeOffset? last = !reader.IsDBNull(0) && DateTimeOffset.TryParseExact(reader.GetString(0), "O",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var attempt) ? attempt : null;
        Version? version = !reader.IsDBNull(1) && Version.TryParse(reader.GetString(1), out var latest) ? latest : null;
        return new ReleaseCheckState(last, version);
    }

    internal void WriteReleaseAttempt(DateTimeOffset at) =>
        WriteReleaseSetting("release_last_attempt", at.ToString("O", CultureInfo.InvariantCulture));

    internal void WriteLatestReleaseVersion(Version version) => WriteReleaseSetting("release_latest_version", version.ToString());

    private void WriteReleaseSetting(string key, string value)
    {
        using var db = Connect();
        using var command = Command(db, null, """
            INSERT INTO app_settings (key, value) VALUES ($key, $value)
            ON CONFLICT (key) DO UPDATE SET value = excluded.value
            """, ("$key", key), ("$value", value));
        command.ExecuteNonQuery();
    }

    public DailyWorkTarget? GetDailyWorkTarget()
    {
        using var db = Connect();
        using var command = Command(db, null, "SELECT value FROM app_settings WHERE key = 'daily_work_target'");
        return DailyWorkTarget.TryParse(command.ExecuteScalar() as string, out var target) ? target : null;
    }

    public void SetDailyWorkTarget(DailyWorkTarget? target)
    {
        using var db = Connect();
        using var command = target is null
            ? Command(db, null, "DELETE FROM app_settings WHERE key = 'daily_work_target'")
            : Command(db, null, """
                INSERT INTO app_settings (key, value) VALUES ('daily_work_target', $value)
                ON CONFLICT (key) DO UPDATE SET value = excluded.value
                """, ("$value", WorkCalendar.IndustrialHours(target.Duration)));
        command.ExecuteNonQuery();
    }

    public WorkSession? OpenSession()
    {
        using var db = Connect();
        using var command = Command(db, null, "SELECT id, start_utc, end_utc, note FROM sessions WHERE end_utc IS NULL");
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadSession(reader) : null;
    }

    public IReadOnlyList<WorkSession> Sessions(DateTimeOffset from, DateTimeOffset until)
    {
        using var db = Connect();
        using var command = Command(db, null, """
            SELECT id, start_utc, end_utc, note FROM sessions
            WHERE start_utc < $until AND (end_utc IS NULL OR end_utc > $from)
            ORDER BY start_utc
            """, ("$from", from.ToUnixTimeSeconds()), ("$until", until.ToUnixTimeSeconds()));
        using var reader = command.ExecuteReader();
        var sessions = new List<WorkSession>();
        while (reader.Read())
            sessions.Add(ReadSession(reader));
        return sessions;
    }

    public WorkSession Start(DateTimeOffset now)
    {
        var start = now.ToUnixTimeSeconds();
        using var db = Connect();
        using var tx = db.BeginTransaction();
        CheckOverlap(db, tx, 0, start, null);
        using var command = Command(db, tx, """
            INSERT INTO sessions (start_utc) VALUES ($start) RETURNING id
            """, ("$start", start));
        var id = (long)command.ExecuteScalar()!;
        tx.Commit();
        return new WorkSession(id, DateTimeOffset.FromUnixTimeSeconds(start), null);
    }

    public void SaveOpenNote(long id, string note)
    {
        using var db = Connect();
        using var command = Command(db, null, "UPDATE sessions SET note = $note WHERE id = $id AND end_utc IS NULL",
            ("$id", id), ("$note", note));
        if (command.ExecuteNonQuery() != 1)
            throw new InvalidOperationException("Der laufende Arbeitsblock existiert nicht mehr.");
    }

    public void Stop(WorkSession session, DateTimeOffset now, string note = "")
    {
        var start = session.Start.ToUnixTimeSeconds();
        var end = now.ToUnixTimeSeconds();
        if (end < start)
            throw new ArgumentException("Die Systemzeit liegt vor dem erfassten Start. Bitte korrigiere die Endzeit manuell.");
        if (start == end)
        {
            if (!string.IsNullOrWhiteSpace(note))
                throw new ArgumentException("Ein Arbeitsblock mit Notiz muss mindestens eine Sekunde dauern. Bitte versuche es erneut.");
            Delete(session.Id);
            return;
        }
        Save(session.Id, session.Start, now, note);
    }

    public void Save(long? id, DateTimeOffset startTime, DateTimeOffset endTime, string note = "")
    {
        var start = startTime.ToUnixTimeSeconds();
        var end = endTime.ToUnixTimeSeconds();
        if (end <= start)
            throw new ArgumentException("Das Ende muss nach dem Start liegen.");

        using var db = Connect();
        using var tx = db.BeginTransaction();
        CheckOverlap(db, tx, id ?? 0, start, end);
        var text = string.IsNullOrWhiteSpace(note) ? "" : note;
        using var command = id is null
            ? Command(db, tx, "INSERT INTO sessions (start_utc, end_utc, note) VALUES ($start, $end, $note)", ("$start", start), ("$end", end), ("$note", text))
            : Command(db, tx, "UPDATE sessions SET start_utc = $start, end_utc = $end, note = $note WHERE id = $id",
                ("$start", start), ("$end", end), ("$note", text), ("$id", id));
        if (command.ExecuteNonQuery() != 1)
            throw new InvalidOperationException("Der Arbeitsblock existiert nicht mehr.");
        tx.Commit();
    }

    public void Delete(long id)
    {
        using var db = Connect();
        using var command = Command(db, null, "DELETE FROM sessions WHERE id = $id", ("$id", id));
        command.ExecuteNonQuery();
    }

    public IReadOnlyDictionary<DateOnly, string> LegacyNotes(DateOnly from, DateOnly through)
    {
        using var db = Connect();
        using var command = Command(db, null, "SELECT day, note FROM daily_notes WHERE day BETWEEN $from AND $through",
            ("$from", DayKey(from)), ("$through", DayKey(through)));
        using var reader = command.ExecuteReader();
        var notes = new Dictionary<DateOnly, string>();
        while (reader.Read())
            notes.Add(ParseDay(reader.GetString(0)), reader.GetString(1));
        return notes;
    }

    public DateOnly? FirstRecordedDay(WorkCalendar calendar)
    {
        using var db = Connect();
        using var command = Command(db, null, "SELECT (SELECT MIN(start_utc) FROM sessions), (SELECT MIN(day) FROM daily_notes)");
        using var reader = command.ExecuteReader();
        reader.Read();
        DateOnly? sessionDay = reader.IsDBNull(0) ? null : calendar.DayOf(DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(0)));
        DateOnly? noteDay = reader.IsDBNull(1) ? null : ParseDay(reader.GetString(1));
        return noteDay is { } note && (sessionDay is null || note < sessionDay.Value) ? noteDay : sessionDay;
    }

    private static DateOnly ParseDay(string day) => DateOnly.ParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static void CheckOverlap(SqliteConnection db, SqliteTransaction tx, long exceptId, long start, long? end)
    {
        using var command = Command(db, tx, """
            SELECT 1 FROM sessions WHERE id <> $id
              AND ($end IS NULL OR start_utc < $end)
              AND (end_utc IS NULL OR end_utc > $start) LIMIT 1
            """, ("$id", exceptId), ("$start", start), ("$end", end));
        if (command.ExecuteScalar() is not null)
            throw new ArgumentException("Der Arbeitsblock überschneidet sich mit einem anderen Block.");
    }

    private SqliteConnection Connect()
    {
        var db = new SqliteConnection(_connectionString);
        try
        {
            db.Open();
            return db;
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    private static SqliteCommand Command(SqliteConnection db, SqliteTransaction? tx, string text, params (string Key, object? Value)[] args)
    {
        var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = text;
        foreach (var (key, value) in args)
            command.Parameters.AddWithValue(key, value ?? DBNull.Value);
        return command;
    }

    private static WorkSession ReadSession(SqliteDataReader reader) => new(reader.GetInt64(0),
        DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(1)),
        reader.IsDBNull(2) ? null : DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(2)), reader.GetString(3));

    private static string DayKey(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
