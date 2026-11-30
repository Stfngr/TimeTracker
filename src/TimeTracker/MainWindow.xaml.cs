using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;
using TimeTracker.Core;

namespace TimeTracker;

public partial class MainWindow : Window
{
    private readonly TimeStore _store;
    private readonly WorkCalendar _calendar;
    private readonly DispatcherTimer _timer;
    private readonly Dictionary<DateOnly, string> _unsavedNotes = [];
    private WorkSession? _running;
    private WorkSession? _recovery;
    private TimeSpan? _lastElapsed;
    private DateOnly _today;
    private DateOnly _selectedDay;
    private IReadOnlyList<WorkSession> _todaySessions = [];
    private IReadOnlyList<WorkSession> _selectedSessions = [];
    private bool _loadingNote;
    private bool _quitting;

    public MainWindow(TimeStore store, WorkCalendar calendar)
    {
        _store = store;
        _calendar = calendar;
        _recovery = _store.OpenSession();
        InitializeComponent();
        _today = _calendar.DayOf(DateTimeOffset.UtcNow);
        LoadDay(_today);
        DayPicker.DisplayDateEnd = _today.ToDateTime(TimeOnly.MinValue);
        DayPicker.SelectedDate = DayPicker.DisplayDateEnd;
        _todaySessions = _selectedSessions;
        Render(DateTimeOffset.UtcNow);
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += Tick;
        _timer.Start();
    }

    public bool HasRecovery => _recovery is not null;

    public void ShowFromTray()
    {
        if (!IsVisible)
            Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_quitting)
        {
            e.Cancel = true;
            if (Guard(FlushNotes))
                Hide();
        }
        base.OnClosing(e);
    }

    public bool TryQuit() => _quitting || Guard(() =>
    {
        StopRunning();
        FlushNotes();
        PrepareForShutdown();
    });

    private void PrepareForShutdown()
    {
        _quitting = true;
        _timer.Stop();
    }

    public void EndWindowsSession()
    {
        if (_quitting)
            return;

        try
        {
            StopRunning();
            FlushNotes();
        }
        catch (Exception ex) when (IsOperationError(ex))
        {
            // Shutdown must not wait on a dialog; an open row can be recovered next time.
            Trace.TraceError(ex.ToString());
        }
    }

    private void Start_Click(object sender, RoutedEventArgs e) => Guard(() =>
    {
        _running = _store.Start(DateTimeOffset.UtcNow);
        RefreshSessions();
    });

    private void Stop_Click(object sender, RoutedEventArgs e) => Guard(() =>
    {
        StopRunning();
        RefreshSessions();
    });

    private void StopRunning()
    {
        if (_running is not { } session)
            return;
        var now = DateTimeOffset.UtcNow;
        if (now.ToUnixTimeSeconds() < session.Start.ToUnixTimeSeconds())
        {
            _running = null;
            _recovery = session;
            Render(now);
            return;
        }
        _store.Stop(session, now);
        _lastElapsed = TimeSpan.FromSeconds(now.ToUnixTimeSeconds() - session.Start.ToUnixTimeSeconds());
        _running = null;
        Render(now);
    }

    private void Tick(object? sender, EventArgs e)
    {
        var now = DateTimeOffset.UtcNow;
        var day = _calendar.DayOf(now);
        if (_today != day)
        {
            var followToday = _selectedDay == _today || _selectedDay > day;
            _today = day;
            DayPicker.DisplayDateEnd = day.ToDateTime(TimeOnly.MinValue);
            if (followToday)
                DayPicker.SelectedDate = DayPicker.DisplayDateEnd;
            Guard(RefreshSessions);
        }
        Render(now);
    }

    private void Today_Click(object sender, RoutedEventArgs e) => DayPicker.SelectedDate = _today.ToDateTime(TimeOnly.MinValue);

    private void Day_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (DayPicker.SelectedDate is not { } date)
        {
            if (_selectedDay != default)
                DayPicker.SelectedDate = _selectedDay.ToDateTime(TimeOnly.MinValue);
            return;
        }
        var day = DateOnly.FromDateTime(date);
        if (day != _selectedDay && !Guard(() => LoadDay(day)))
            DayPicker.SelectedDate = _selectedDay.ToDateTime(TimeOnly.MinValue);
    }

    private void LoadDay(DateOnly day)
    {
        var notes = _store.Notes(day, day);
        var sessions = ReadDay(day);
        _selectedDay = day;
        _selectedSessions = sessions;
        _loadingNote = true;
        try
        {
            var hasDraft = _unsavedNotes.TryGetValue(day, out var draft);
            NoteBox.Text = hasDraft ? draft! : notes.GetValueOrDefault(day) ?? "";
            NoteStatus.Text = hasDraft ? "Nicht gespeichert" : "Wird automatisch gespeichert";
        }
        finally { _loadingNote = false; }
        UpdateGrid();
        Render(DateTimeOffset.UtcNow);
    }

    private IReadOnlyList<WorkSession> ReadDay(DateOnly day) =>
        _store.Sessions(_calendar.StartOf(day), _calendar.StartOf(day.AddDays(1)));

    private void RefreshSessions()
    {
        _todaySessions = ReadDay(_today);
        _selectedSessions = _selectedDay == _today ? _todaySessions : ReadDay(_selectedDay);
        UpdateGrid();
        Render(DateTimeOffset.UtcNow);
    }

    private void UpdateGrid()
    {
        var selectedId = (SessionGrid.SelectedItem as SessionRow)?.Session.Id;
        var rows = _selectedSessions.Where(x => x.End is not null || x.Id == _running?.Id)
            .Select(x => new SessionRow(x, FormatMoment(x.Start), x.End is { } end ? FormatMoment(end) : "Läuft…"))
            .ToList();
        SessionGrid.ItemsSource = rows;
        SessionGrid.SelectedItem = rows.Find(x => x.Session.Id == selectedId);
        UpdateEditButtons();
    }

    private string FormatMoment(DateTimeOffset moment) => _calendar.DayOf(moment) == _selectedDay
        ? $"{_calendar.Local(moment):HH:mm:ss}"
        : $"{_calendar.Local(moment):dd.MM.yyyy HH:mm:ss}";

    private void Render(DateTimeOffset now)
    {
        var elapsed = _running is { } session && now > session.Start ? now - session.Start : TimeSpan.Zero;
        var todayTotal = _calendar.Total(_today, _todaySessions, now, _running?.Id);
        var selectedTotal = _calendar.Total(_selectedDay, _selectedSessions, now, _running?.Id);
        SessionTimeLabel.Text = _running is not null ? "Laufende Sitzung" : _lastElapsed is not null ? "Letzte Sitzung" : "Sitzungsdauer";
        SessionTime.Text = _running is not null ? WorkCalendar.Live(elapsed) : WorkCalendar.HoursMinutes(_lastElapsed ?? TimeSpan.Zero);
        TodayTime.Text = _running is not null ? WorkCalendar.Live(todayTotal) : WorkCalendar.HoursMinutes(todayTotal);
        TodayIndustrial.Text = $"{WorkCalendar.IndustrialHours(todayTotal)} Industriestunden";
        var dayHours = _running is not null && _selectedDay == _today ? WorkCalendar.Live(selectedTotal) : WorkCalendar.HoursMinutes(selectedTotal);
        DayTotal.Text = $"{dayHours} h  ·  {WorkCalendar.IndustrialHours(selectedTotal)} Industriestunden";
        StartButton.IsEnabled = _running is null && _recovery is null;
        StopButton.IsEnabled = _running is not null;
        RecoveryBanner.Visibility = _recovery is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Session_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateEditButtons();

    private void UpdateEditButtons() => EditButton.IsEnabled = DeleteButton.IsEnabled = SelectedCompleted is not null;

    private WorkSession? SelectedCompleted => (SessionGrid.SelectedItem as SessionRow)?.Session is { End: not null } selected ? selected : null;

    private void Add_Click(object sender, RoutedEventArgs e) => Guard(() => OpenEditor(null));

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedCompleted is { } selected)
            Guard(() => OpenEditor(selected));
    }

    private void Recover_Click(object sender, RoutedEventArgs e)
    {
        if (_recovery is { } session)
            Guard(() => OpenEditor(session));
    }

    private void OpenEditor(WorkSession? session)
    {
        FlushNotes();
        var dialog = new SessionDialog(_store, _calendar, _selectedDay, session) { Owner = this };
        if (dialog.ShowDialog() != true)
            return;
        if (session is { End: null })
            _recovery = null;
        if (dialog.SavedNoteDay == _selectedDay)
            LoadDay(_selectedDay);
        RefreshSessions();
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedCompleted is { } selected && MessageBox.Show(this, "Diesen Arbeitsblock endgültig löschen? Die Tagesnotiz bleibt bestehen.",
                "Arbeitsblock löschen", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
            Guard(() =>
            {
                _store.Delete(selected.Id);
                RefreshSessions();
            });
    }

    private void Note_Changed(object sender, TextChangedEventArgs e)
    {
        if (_loadingNote || _selectedDay == default)
            return;
        _unsavedNotes[_selectedDay] = NoteBox.Text;
        try
        {
            SaveDraft(_selectedDay);
            NoteStatus.Text = "Gespeichert";
            NoteStatus.ToolTip = null;
        }
        catch (SqliteException ex)
        {
            NoteStatus.Text = "Nicht gespeichert – wird erneut versucht";
            NoteStatus.ToolTip = ex.Message;
        }
    }

    private void SaveDraft(DateOnly day)
    {
        _store.SaveNote(day, _unsavedNotes[day]);
        _unsavedNotes.Remove(day);
    }

    private void FlushNotes()
    {
        if (_unsavedNotes.Count == 0)
            return;
        foreach (var day in _unsavedNotes.Keys.ToArray())
            SaveDraft(day);
        NoteStatus.Text = "Gespeichert";
        NoteStatus.ToolTip = null;
    }

    private void Export_Click(object sender, RoutedEventArgs e) => Guard(() =>
    {
        var today = _calendar.DayOf(DateTimeOffset.UtcNow);
        var history = _store.ReportExports();
        var outstanding = ReportPeriod.Outstanding(_store.FirstRecordedDay(_calendar) ?? today, today, history);
        var lastReport = history.FirstOrDefault() is { } last
            ? $"Letzter Report: {_calendar.Local(last.CreatedAt):dd.MM.yyyy HH:mm}\nBerichtszeitraum: {last.Period.From:dd.MM.yyyy} bis {last.Period.Through:dd.MM.yyyy}"
            : "Noch kein Report in der Exporthistorie.";
        var options = new OptionsDialog(_selectedDay > today ? today : _selectedDay, today, outstanding, lastReport) { Owner = this };
        if (options.ShowDialog() != true || options.Period is not { } period)
            return;
        var file = new SaveFileDialog
        {
            Title = "CSV-Report speichern", Filter = "CSV-Datei (*.csv)|*.csv", DefaultExt = ".csv",
            FileName = $"Arbeitszeit_{period.From:yyyy-MM-dd}_{period.Through:yyyy-MM-dd}.csv"
        };
        if (file.ShowDialog(this) != true)
            return;
        if (options.IncludeNotes)
            FlushNotes();
        var now = DateTimeOffset.UtcNow;
        var sessions = _store.Sessions(_calendar.StartOf(period.From), _calendar.StartOf(period.Through.AddDays(1)));
        var notes = options.IncludeNotes ? _store.Notes(period.From, period.Through) : new Dictionary<DateOnly, string>();
        CsvReport.Write(file.FileName, period.From, period.Through, options.IncludeNotes, _calendar, sessions, notes, now, _running?.Id);
        try
        {
            _store.RecordReport(new ReportExport(period, now, _calendar.DayOf(now)));
        }
        catch (SqliteException ex)
        {
            MessageBox.Show(this, $"Die CSV-Datei wurde gespeichert, konnte aber nicht in die Exporthistorie übernommen werden.\n\n{ex.Message}",
                "Report exportieren", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        MessageBox.Show(this, "Der CSV-Report wurde gespeichert.", "Report exportieren", MessageBoxButton.OK, MessageBoxImage.Information);
    });

    private void Settings_Click(object sender, RoutedEventArgs e) => Guard(() =>
    {
        var darkMode = _store.DarkModeEnabled();
        var dialog = new OptionsDialog(WindowsStartup.Enabled, darkMode, _running is not null) { Owner = this };
        if (dialog.ShowDialog() != true || _quitting)
            return;

        if (dialog.DeleteDatabaseRequested)
        {
            if (_running is not null)
                throw new InvalidOperationException("Stoppe zuerst die laufende Zeiterfassung.");
            _store.DeleteDatabase();
            _unsavedNotes.Clear();
            PrepareForShutdown();
            Application.Current.Shutdown();
            return;
        }

        WindowsStartup.Set(dialog.StartupEnabled);
        if (dialog.DarkModeEnabled != darkMode)
        {
            _store.SetDarkMode(dialog.DarkModeEnabled);
            ((App)Application.Current).ApplyTheme(dialog.DarkModeEnabled);
        }
    });

    private bool Guard(Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception ex) when (IsOperationError(ex))
        {
            var message = $"Der Vorgang konnte nicht abgeschlossen werden.\n\n{ex.Message}";
            if (IsVisible)
                MessageBox.Show(this, message, "TimeTracker", MessageBoxButton.OK, MessageBoxImage.Error);
            else
                MessageBox.Show(message, "TimeTracker", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    private static bool IsOperationError(Exception ex) =>
        ex is SqliteException or IOException or UnauthorizedAccessException or SecurityException or ArgumentException or InvalidOperationException;

    private sealed record SessionRow(WorkSession Session, string Start, string End);
}
