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
    private WorkSession? _running;
    private TimeSpan? _lastElapsed;
    private DailyWorkTarget? _dailyTarget;
    private DateOnly _today;
    private DateOnly _selectedDay;
    private IReadOnlyList<WorkSession> _todaySessions = [];
    private IReadOnlyList<WorkSession> _selectedSessions = [];
    private bool _noteDraftFailed;
    private bool _quitting;
    private readonly bool _preview;
    private readonly Version? _previousInstalledVersion;
    private bool _startupTourChecked;
    private Version? _tourVersionToAcknowledge;
    private IReadOnlyList<TourStep> _tourSteps = [];
    private int _tourIndex;
    private string? _tourTitle;

    public MainWindow(TimeStore store, WorkCalendar calendar, bool preview = false, Version? previousInstalledVersion = null)
    {
        _store = store;
        _calendar = calendar;
        _preview = preview;
        _previousInstalledVersion = previousInstalledVersion;
        _dailyTarget = _store.GetDailyWorkTarget();
        var running = _store.OpenSession();
        InitializeComponent();
        if (_preview)
        {
            Title = "TimeTracker – Einführungsvorschau";
            PreviewActions.Visibility = Visibility.Visible;
            PreviewHint.Visibility = Visibility.Visible;
        }
        NoteBox.Text = running?.Note ?? "";
        _running = running;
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

    public void ShowFromTray()
    {
        if (!IsVisible)
            Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
        if (!_startupTourChecked)
            Guard(OfferStartupTour);
    }

    private void OfferStartupTour()
    {
        if (_preview)
        {
            ShowTour(GuidedTour.FullTour());
        }
        else
        {
            var assembly = typeof(App).Assembly.GetName().Version!;
            var current = new Version(assembly.Major, assembly.Minor, assembly.Build);
            var previous = _store.GetGuidedTourVersion() ?? _previousInstalledVersion;
            if (previous is null || previous < current)
            {
                var steps = GuidedTour.ForStartup(current, previous);
                if (steps.Count == 0)
                    _store.SetGuidedTourVersion(current);
                else
                {
                    _tourVersionToAcknowledge = current;
                    ShowTour(steps, previous is null ? null : "Neu in dieser Version");
                }
            }
        }
        _startupTourChecked = true;
    }

    private void ShowTour(IReadOnlyList<TourStep> steps, string? title = null)
    {
        _tourSteps = steps;
        _tourTitle = title;
        _tourIndex = 0;
        RenderTourStep();
        TourOverlay.FocusNext();
    }

    private void RenderTourStep()
    {
        var step = _tourSteps[_tourIndex];
        FrameworkElement anchor = step.Anchor switch
        {
            "tracking" => StartButton,
            "stop" => StopButton,
            "notes" => NoteLabel,
            "day" => DayPicker,
            "editing" => AddButton,
            "report" => ReportButton,
            "settings" => SettingsButton,
            "tray" => WindowHeading,
            _ => throw new InvalidOperationException($"Unbekannter Tour-Schritt: {step.Anchor}"),
        };
        var heading = $"{_tourIndex + 1}/{_tourSteps.Count} · {step.Title}";
        if (_tourTitle is not null)
            heading = $"{_tourTitle} · {heading}";
        TourOverlay.ShowStep(anchor, heading, step.Description,
            canGoBack: _tourIndex > 0, last: _tourIndex + 1 == _tourSteps.Count);
    }

    private void TourBack_Click(object? sender, EventArgs e)
    {
        if (_tourIndex == 0)
            return;
        _tourIndex--;
        RenderTourStep();
        if (_tourIndex == 0)
            TourOverlay.FocusNext();
    }

    private void TourNext_Click(object? sender, EventArgs e)
    {
        if (_tourIndex + 1 == _tourSteps.Count)
            TourDone_Click(sender, e);
        else
        {
            _tourIndex++;
            RenderTourStep();
        }
    }

    private void TourDone_Click(object? sender, EventArgs e) => Guard(() =>
    {
        if (_tourVersionToAcknowledge is { } version)
        {
            _store.SetGuidedTourVersion(version);
            _tourVersionToAcknowledge = null;
        }
        TourOverlay.Dismiss();
        if (!StartButton.Focus())
            StopButton.Focus();
    });

    private void PreviewFirstRun_Click(object sender, RoutedEventArgs e) => ShowTour(GuidedTour.FullTour());

    private void PreviewUpdate_Click(object sender, RoutedEventArgs e) =>
        ShowTour(GuidedTour.ForStartup(GuidedTour.FirstTourVersion, new Version(1, 2, 0)), "Neu seit Version 1.2.0");

    private void PreviewReplay_Click(object sender, RoutedEventArgs e) => ShowTour(GuidedTour.FullTour(), "Einführung");

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_preview && !_quitting)
            PrepareForShutdown();
        if (!_quitting)
        {
            e.Cancel = true;
            Hide();
        }
        base.OnClosing(e);
    }

    public bool TryQuit() => _quitting || Guard(() =>
    {
        RetryUnsavedNoteDraft();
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
            RetryUnsavedNoteDraft();
        }
        catch (Exception ex) when (IsOperationError(ex))
        {
            // Windows shutdown must not wait on a dialog. The persisted block remains open.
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
        if (_running is not { } session)
            return;
        var now = DateTimeOffset.UtcNow;
        if (now < session.Start)
            throw new InvalidOperationException("Die Systemzeit liegt vor dem erfassten Start. Bitte prüfe die Windows-Uhr und versuche es erneut.");

        var end = now;
        if (session.RequiresEndConfirmation(now))
        {
            var dialog = new StopSessionDialog(_calendar, session.Start, now) { Owner = this };
            if (dialog.ShowDialog() != true || _quitting || dialog.End is not { } confirmedEnd)
                return;
            end = confirmedEnd;
        }

        _store.Stop(session, end, NoteBox.Text);
        _lastElapsed = TimeSpan.FromSeconds(end.ToUnixTimeSeconds() - session.Start.ToUnixTimeSeconds());
        _running = null;
        ResetNoteEditor();
        RefreshSessions();
    });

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
        var legacyNote = _store.LegacyNotes(day, day).GetValueOrDefault(day) ?? "";
        var sessions = ReadDay(day);
        _selectedDay = day;
        _selectedSessions = sessions;
        LegacyNoteBox.Text = legacyNote;
        LegacyNotePanel.Visibility = legacyNote.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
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
        if (_dailyTarget is { } target && target.BalanceFor(_selectedDay, selectedTotal) is { } balance)
        {
            DayTarget.Text = $"Soll: {WorkCalendar.IndustrialHours(target.Duration)} h  ·  ";
            DayBalance.Text = $"Saldo: {WorkCalendar.SignedIndustrialHours(balance)} h";
            DayBalance.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty,
                balance < TimeSpan.Zero ? "ErrorInk" : "TrackingActive");
            DayTargets.Visibility = Visibility.Visible;
        }
        else
        {
            DayTargets.Visibility = Visibility.Collapsed;
        }
        StartButton.IsEnabled = _running is null;
        StopButton.IsEnabled = _running is not null;
        NoteBox.IsEnabled = _running is not null;
        NoteStatus.Text = _running is null
            ? "Erfassung starten"
            : (_noteDraftFailed ? "Entwurf nicht gespeichert" : "Wird mit Stopp gespeichert");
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

    private void OpenEditor(WorkSession? session)
    {
        var dialog = new SessionDialog(_store, _calendar, _selectedDay, session) { Owner = this };
        if (dialog.ShowDialog() == true)
            RefreshSessions();
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedCompleted is { } selected && MessageBox.Show(this, "Diesen Arbeitsblock und seine Notiz endgültig löschen?",
                "Arbeitsblock löschen", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
            Guard(() =>
            {
                _store.Delete(selected.Id);
                RefreshSessions();
            });
    }

    private void Note_Changed(object sender, TextChangedEventArgs e)
    {
        if (_running is not { } session)
            return;
        try
        {
            SaveNoteDraft(session.Id);
        }
        catch (Exception ex) when (ex is SqliteException or InvalidOperationException)
        {
            _noteDraftFailed = true;
            NoteStatus.ToolTip = ex.Message;
        }
    }

    private void RetryUnsavedNoteDraft()
    {
        if (_noteDraftFailed && _running is { } session)
            SaveNoteDraft(session.Id);
    }

    private void SaveNoteDraft(long sessionId)
    {
        _store.SaveOpenNote(sessionId, NoteBox.Text);
        ClearNoteError();
    }

    private void ResetNoteEditor()
    {
        NoteBox.Clear();
        ClearNoteError();
    }

    private void ClearNoteError()
    {
        _noteDraftFailed = false;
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
        if (_preview)
        {
            MessageBox.Show(this, "In der Vorschau wird keine CSV-Datei geschrieben.", Title);
            return;
        }
        var file = new SaveFileDialog
        {
            Title = "CSV-Report speichern", Filter = "CSV-Datei (*.csv)|*.csv", DefaultExt = ".csv",
            FileName = $"Arbeitszeit_{period.From:yyyy-MM-dd}_{period.Through:yyyy-MM-dd}.csv"
        };
        if (file.ShowDialog(this) != true)
            return;
        if (options.IncludeNotes)
            RetryUnsavedNoteDraft();
        var now = DateTimeOffset.UtcNow;
        var sessions = _store.Sessions(_calendar.StartOf(period.From), _calendar.StartOf(period.Through.AddDays(1)));
        var legacyNotes = options.IncludeNotes ? _store.LegacyNotes(period.From, period.Through) : new Dictionary<DateOnly, string>();
        CsvReport.Write(file.FileName, period.From, period.Through, options.IncludeNotes, _calendar, sessions, legacyNotes, now, _running?.Id);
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
        var dialog = new OptionsDialog(!_preview && WindowsStartup.Enabled, darkMode, _dailyTarget, _running is not null, _preview) { Owner = this };
        if (dialog.ShowDialog() != true || _quitting)
            return;

        if (dialog.RestartTourRequested)
        {
            ShowTour(GuidedTour.FullTour(), "Einführung");
            return;
        }

        if (dialog.DeleteDatabaseRequested)
        {
            if (_preview)
                return;
            if (_running is not null)
                throw new InvalidOperationException("Stoppe zuerst die laufende Zeiterfassung.");
            _store.DeleteDatabase();
            PrepareForShutdown();
            Application.Current.Shutdown();
            return;
        }

        if (!_preview)
            WindowsStartup.Set(dialog.StartupEnabled);
        if (dialog.DarkModeEnabled != darkMode)
        {
            _store.SetDarkMode(dialog.DarkModeEnabled);
            ((App)Application.Current).ApplyTheme(dialog.DarkModeEnabled);
        }
        if (dialog.DailyTarget != _dailyTarget)
        {
            _store.SetDailyWorkTarget(dialog.DailyTarget);
            _dailyTarget = dialog.DailyTarget;
            Render(DateTimeOffset.UtcNow);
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

    private sealed record SessionRow(WorkSession Session, string Start, string End)
    {
        public string Note => Session.End is not null ? Session.Note : "";
        public string NotePreview => Note.Split(['\r', '\n'], 2)[0];
    }
}
