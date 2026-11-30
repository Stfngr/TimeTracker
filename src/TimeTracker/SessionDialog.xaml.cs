using System;
using System.Windows;
using Microsoft.Data.Sqlite;
using TimeTracker.Core;

namespace TimeTracker;

public partial class SessionDialog : Window
{
    private readonly TimeStore _store;
    private readonly WorkCalendar _calendar;
    private readonly WorkSession? _session;
    private readonly bool _recovery;

    public SessionDialog(TimeStore store, WorkCalendar calendar, DateOnly day, WorkSession? session)
    {
        _store = store;
        _calendar = calendar;
        _session = session;
        _recovery = session is { End: null };
        InitializeComponent();

        Title = _recovery ? "Sitzung wiederherstellen" : session is null ? "Arbeitsblock nachtragen" : "Arbeitsblock bearbeiten";
        Instructions.Text = _recovery
            ? "Wähle die tatsächliche Endzeit aus oder verwirf die offene Sitzung."
            : "Wähle Stunde und Minute für Start und Ende. Für einen Block über Mitternacht wähle das passende Enddatum.";
        if (_recovery)
            DiscardButton.Visibility = Visibility.Visible;
        NoteBox.Text = session?.Note ?? "";

        var now = DateTimeOffset.UtcNow;
        var today = _calendar.DayOf(now);
        StartDate.DisplayDateEnd = EndDate.DisplayDateEnd = today.ToDateTime(TimeOnly.MinValue);
        StartDate.SelectedDate = session is null ? day.ToDateTime(TimeOnly.MinValue) : _calendar.Local(session.Start).Date;
        EndDate.SelectedDate = session?.End is { } end ? _calendar.Local(end).Date : StartDate.SelectedDate;
        var current = _calendar.Local(now);
        var currentTime = new TimeOnly(current.Hour, current.Minute);
        var hourAgo = current.Hour > 0 ? currentTime.AddHours(-1) : TimeOnly.MinValue;
        StartTime.SelectedTime = session is not null ? LocalMinute(session.Start) : day == today ? hourAgo : new TimeOnly(9, 0);
        EndTime.SelectedTime = _recovery ? null : session?.End is { } finish ? LocalMinute(finish) : day == today ? currentTime : new TimeOnly(17, 0);
        Loaded += (_, _) => (_recovery ? EndTime : StartTime).FocusHours();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (StartDate.SelectedDate is not { } startDate || EndDate.SelectedDate is not { } endDate ||
            StartTime.SelectedTime is not { } startTime || EndTime.SelectedTime is not { } endTime)
        {
            Error.Text = "Bitte wähle für Start und Ende ein Datum, eine Stunde und eine Minute.";
            return;
        }

        TrySave(() =>
        {
            var start = ResolveTime(DateOnly.FromDateTime(startDate), startTime, _session?.Start);
            var end = ResolveTime(DateOnly.FromDateTime(endDate), endTime, _session?.End);
            if (end > DateTimeOffset.UtcNow)
                throw new ArgumentException("Das Ende darf nicht in der Zukunft liegen.");
            _store.Save(_session?.Id, start, end, NoteBox.Text);
            NoteBox.Clear();
        });
    }

    private void Discard_Click(object sender, RoutedEventArgs e)
    {
        if (_session is not null && MessageBox.Show(this, "Offene Sitzung endgültig verwerfen?", Title,
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
            TrySave(() => _store.Delete(_session.Id));
    }

    private void TrySave(Action save)
    {
        try
        {
            save();
            DialogResult = true;
        }
        catch (Exception ex) when (ex is ArgumentException or SqliteException or InvalidOperationException)
        {
            Error.Text = ex.Message;
        }
    }

    private TimeOnly LocalMinute(DateTimeOffset time)
    {
        var local = _calendar.Local(time);
        return new TimeOnly(local.Hour, local.Minute);
    }

    private DateTimeOffset ResolveTime(DateOnly day, TimeOnly time, DateTimeOffset? original)
    {
        // An unchanged picker value must keep the stored seconds and UTC offset.
        if (original is { } value && _calendar.DayOf(value) == day && LocalMinute(value) == time)
            return value;
        return _calendar.FromLocal(day, time);
    }
}
