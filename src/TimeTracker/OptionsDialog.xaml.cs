using System.Windows;
using TimeTracker.Core;

namespace TimeTracker;

public partial class OptionsDialog : Window
{
    public OptionsDialog(bool startupEnabled, AppTheme theme, DailyWorkTarget? dailyTarget, bool isTracking, bool preview)
    {
        InitializeComponent();
        StartupBox.IsChecked = startupEnabled;
        StartupBox.IsEnabled = !preview;
        ThemeBox.SelectedValue = theme;
        DailyTargetBox.Text = dailyTarget is null ? "" : WorkCalendar.IndustrialHours(dailyTarget.Duration);
        DeleteDatabaseButton.IsEnabled = !isTracking && !preview;
        if (preview)
            DeleteDatabaseHint.Text = "Die Vorschau verwendet keine Datenbankdatei.";
        else if (isTracking)
            DeleteDatabaseHint.Text = "Stoppe zuerst die laufende Zeiterfassung, um die Datenbank löschen zu können.";
    }

    public bool StartupEnabled => StartupBox.IsChecked == true;
    public AppTheme SelectedTheme => ThemeBox.SelectedValue is AppTheme theme ? theme : AppTheme.Light;
    public DailyWorkTarget? DailyTarget { get; private set; }
    public bool DeleteDatabaseRequested { get; private set; }
    public bool RestartTourRequested { get; private set; }

    private void RestartTour_Click(object sender, RoutedEventArgs e)
    {
        RestartTourRequested = true;
        DialogResult = true;
    }

    private void DeleteDatabase_Click(object sender, RoutedEventArgs e)
    {
        if (!DeleteDatabaseButton.IsEnabled)
            return;

        var confirmation = new DeleteDatabaseDialog { Owner = this };
        if (confirmation.ShowDialog() != true)
            return;

        DeleteDatabaseRequested = true;
        DialogResult = true;
    }

    private void Accept_Click(object sender, RoutedEventArgs e)
    {
        if (!DailyWorkTarget.TryParse(DailyTargetBox.Text, out var target))
        {
            Error.Text = "Bitte gib eine Sollzeit von 0,01 bis 24,00 mit höchstens zwei Nachkommastellen ein oder lass das Feld leer.";
            Error.Visibility = Visibility.Visible;
            DailyTargetBox.Focus();
            DailyTargetBox.SelectAll();
            return;
        }
        DailyTarget = target;
        DialogResult = true;
    }
}
