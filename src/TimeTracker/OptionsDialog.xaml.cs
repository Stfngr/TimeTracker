using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using TimeTracker.Core;

namespace TimeTracker;

public partial class OptionsDialog : Window
{
    private enum ReportMode { Month, Custom, SinceLast }

    private readonly bool _settings;
    private readonly DateOnly _today;
    private readonly ReportPeriod? _outstanding;
    private bool _ready;

    public OptionsDialog(DateOnly day, DateOnly today, ReportPeriod outstanding, string lastReport)
    {
        InitializeComponent();
        Title = "Report exportieren";
        _today = today;
        _outstanding = outstanding;
        LastReport.Text = lastReport;
        MonthBox.ItemsSource = Enumerable.Range(1, 12).Select(CultureInfo.GetCultureInfo("de-DE").DateTimeFormat.GetMonthName);
        MonthBox.SelectedIndex = day.Month - 1;
        var firstYear = FromPicker.DisplayDateStart?.Year ?? 1900;
        YearBox.ItemsSource = Enumerable.Range(firstYear, today.Year - firstYear + 1).Reverse();
        YearBox.SelectedItem = day.Year;
        FromPicker.DisplayDateEnd = ThroughPicker.DisplayDateEnd = today.ToDateTime(TimeOnly.MinValue);
        FromPicker.SelectedDate = new DateTime(day.Year, day.Month, 1);
        ThroughPicker.SelectedDate = day.ToDateTime(TimeOnly.MinValue);
        _ready = true;
        ModeBox.SelectedIndex = (int)ReportMode.Month;
    }

    public OptionsDialog(bool startupEnabled, bool darkModeEnabled, DailyWorkTarget? dailyTarget, bool isTracking, bool preview)
    {
        InitializeComponent();
        _settings = true;
        Title = "Einstellungen";
        ReportOptions.Visibility = Visibility.Collapsed;
        SettingsOptions.Visibility = Visibility.Visible;
        StartupBox.IsChecked = startupEnabled;
        StartupBox.IsEnabled = !preview;
        DarkModeBox.IsChecked = darkModeEnabled;
        DailyTargetBox.Text = dailyTarget is null ? "" : WorkCalendar.IndustrialHours(dailyTarget.Duration);
        DeleteDatabaseButton.IsEnabled = !isTracking && !preview;
        if (preview)
            DeleteDatabaseHint.Text = "Die Vorschau verwendet keine Datenbankdatei.";
        else if (isTracking)
            DeleteDatabaseHint.Text = "Stoppe zuerst die laufende Zeiterfassung, um die Datenbank löschen zu können.";
        AcceptButton.Content = "Speichern";
    }

    public ReportPeriod? Period { get; private set; }
    public bool IncludeNotes => IncludeNotesBox.IsChecked == true;
    public bool StartupEnabled => StartupBox.IsChecked == true;
    public bool DarkModeEnabled => DarkModeBox.IsChecked == true;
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
        if (!_settings || !DeleteDatabaseButton.IsEnabled)
            return;

        var confirmation = new DeleteDatabaseDialog { Owner = this };
        if (confirmation.ShowDialog() != true)
            return;

        DeleteDatabaseRequested = true;
        DialogResult = true;
    }

    private void Period_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_ready)
            UpdatePeriod();
    }

    private void UpdatePeriod()
    {
        var mode = (ReportMode)ModeBox.SelectedIndex;
        MonthOptions.Visibility = mode == ReportMode.Month ? Visibility.Visible : Visibility.Collapsed;
        CustomOptions.Visibility = mode == ReportMode.Custom ? Visibility.Visible : Visibility.Collapsed;
        Period = mode switch
        {
            ReportMode.Month when YearBox.SelectedItem is int year && MonthBox.SelectedIndex >= 0 =>
                ReportPeriod.ForMonth(year, MonthBox.SelectedIndex + 1, _today),
            ReportMode.Custom when FromPicker.SelectedDate is { } from && ThroughPicker.SelectedDate is { } through && from <= through =>
                new ReportPeriod(DateOnly.FromDateTime(from), DateOnly.FromDateTime(through)),
            ReportMode.SinceLast => _outstanding,
            _ => null,
        };
        PeriodPreview.Text = Period is { } period ? $"Export: {period.From:dd.MM.yyyy} bis {period.Through:dd.MM.yyyy}" : "";
        ProvisionalNotice.Visibility = Period?.Through == _today ? Visibility.Visible : Visibility.Collapsed;
        AcceptButton.IsEnabled = Period is not null;
        Error.Visibility = Period is not null ? Visibility.Collapsed : Visibility.Visible;
        Error.Text = mode == ReportMode.Month ? "Bitte wähle einen Monat, der bereits begonnen hat." : "Bitte wähle einen gültigen Zeitraum.";
    }

    private void Accept_Click(object sender, RoutedEventArgs e)
    {
        if (!_settings)
        {
            UpdatePeriod();
            if (Period is null)
                return;
        }
        else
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
        }
        DialogResult = true;
    }
}
