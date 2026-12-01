using System;
using System.Windows;
using TimeTracker.Core;

namespace TimeTracker;

public partial class StopSessionDialog : Window
{
    private readonly WorkCalendar _calendar;
    private readonly DateTimeOffset _start;

    public StopSessionDialog(WorkCalendar calendar, DateTimeOffset start, DateTimeOffset now)
    {
        _calendar = calendar;
        _start = start;
        InitializeComponent();

        var localStart = calendar.Local(start);
        Instructions.Text = $"Dieser Arbeitsblock läuft seit {localStart:dd.MM.yyyy HH:mm} ({WorkCalendar.Live(now - start)} h). " +
            "Wenn du früher gegangen bist, wähle das Datum und die tatsächliche Endzeit.";
        EndDate.DisplayDateStart = localStart.Date;
        EndDate.DisplayDateEnd = calendar.Local(now).Date;
        EndDate.SelectedDate = localStart.Date;
        Loaded += (_, _) => EndTime.FocusHours();
    }

    public DateTimeOffset? End { get; private set; }

    private void StopNow_Click(object sender, RoutedEventArgs e)
    {
        var now = DateTimeOffset.UtcNow;
        ConfirmEnd(now, now);
    }

    private void UseEndTime_Click(object sender, RoutedEventArgs e)
    {
        if (EndDate.SelectedDate is not { } date || EndTime.SelectedTime is not { } time)
        {
            ShowError("Bitte wähle ein Enddatum, eine Stunde und eine Minute.");
            return;
        }

        try
        {
            ConfirmEnd(_calendar.FromLocal(DateOnly.FromDateTime(date), time), DateTimeOffset.UtcNow);
        }
        catch (ArgumentException ex)
        {
            ShowError(ex.Message);
        }
    }

    private void ConfirmEnd(DateTimeOffset end, DateTimeOffset now)
    {
        if (end <= _start)
            ShowError("Das Ende muss nach dem Start liegen.");
        else if (end > now)
            ShowError("Das Ende darf nicht in der Zukunft liegen.");
        else
        {
            End = end;
            DialogResult = true;
        }
    }

    private void ShowError(string message)
    {
        Error.Text = message;
        Error.Visibility = Visibility.Visible;
    }
}
