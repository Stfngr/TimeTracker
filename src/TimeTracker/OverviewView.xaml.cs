using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using TimeTracker.Core;

namespace TimeTracker;

public partial class OverviewView : UserControl
{
    private TimeStore _store = null!;
    private WorkCalendar _calendar = null!;
    private Func<Action, bool> _guard = null!;
    private WorkOverview? _overview;
    private OverviewFilter _filter = OverviewFilter.Month;
    private DateOnly _anchor;
    private bool _preview;
    private bool _updatingFilter;

    public OverviewView()
    {
        InitializeComponent();
        FilterBox.SelectedIndex = (int)_filter;
    }

    public event EventHandler? BackRequested;

    internal void Initialize(TimeStore store, WorkCalendar calendar, bool preview, Func<Action, bool> guard)
    {
        _store = store;
        _calendar = calendar;
        _preview = preview;
        _guard = guard;
        if (preview)
        {
            CsvButton.ToolTip = PdfButton.ToolTip = "Die Vorschau schreibt keine Dateien.";
            ToolTipService.SetShowOnDisabled(CsvButton, true);
            ToolTipService.SetShowOnDisabled(PdfButton, true);
        }
    }

    internal void Open()
    {
        Load(_filter, _anchor == default ? Today() : _anchor);
        Visibility = Visibility.Visible;
        BackButton.Focus();
    }

    private DateOnly Today() => _calendar.DayOf(DateTimeOffset.UtcNow);

    private void Load(OverviewFilter filter, DateOnly anchor)
    {
        var overview = WorkOverview.Read(_store, _calendar, filter, anchor, DateTimeOffset.UtcNow);
        _overview = overview;
        _filter = filter;
        _anchor = anchor <= overview.Today ? anchor : overview.Today;

        var german = CultureInfo.GetCultureInfo("de-DE");
        var title = filter switch
        {
            OverviewFilter.Month => overview.Period.From.ToString("MMMM yyyy", german),
            OverviewFilter.Week => $"KW {ISOWeek.GetWeekOfYear(overview.Period.From.ToDateTime(TimeOnly.MinValue)):00}",
            _ => "Alle Einträge",
        };
        PeriodLabel.Text = $"{title} · {overview.DateRange}";
        SnapshotLabel.Text = $"Laufende Erfassung: Stand {overview.CapturedAt:HH:mm:ss}";
        SnapshotLabel.Visibility = overview.HasRunningBlock ? Visibility.Visible : Visibility.Collapsed;
        PeriodNavigation.Visibility = filter == OverviewFilter.All ? Visibility.Collapsed : Visibility.Visible;
        PreviousButton.IsEnabled = overview.FirstRecordedDay is { } first && first < overview.Period.From;
        NextButton.IsEnabled = overview.Period.Through < overview.Today;

        Rows.ItemsSource = overview.Days.SelectMany(Entries).ToList();
        var hasData = overview.Days.Count != 0;
        ColumnHeadings.Visibility = hasData ? Visibility.Visible : Visibility.Collapsed;
        EmptyMessage.Visibility = hasData ? Visibility.Collapsed : Visibility.Visible;
        CsvButton.IsEnabled = PdfButton.IsEnabled = hasData && !_preview;
    }

    private static IEnumerable<object> Entries(OverviewDay day)
    {
        yield return day;
        foreach (var block in day.Blocks)
            yield return block;
        if (!string.IsNullOrWhiteSpace(day.LegacyNote))
            yield return new OverviewLegacyNote(day.LegacyNote);
    }

    private void Filter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_overview is null || _updatingFilter || FilterBox.SelectedIndex < 0)
            return;
        if (!_guard(() => Load((OverviewFilter)FilterBox.SelectedIndex, _anchor)))
        {
            _updatingFilter = true;
            FilterBox.SelectedIndex = (int)_filter;
            _updatingFilter = false;
        }
    }

    private void Previous_Click(object sender, RoutedEventArgs e) => Move(-1);
    private void Next_Click(object sender, RoutedEventArgs e) => Move(1);
    private void Current_Click(object sender, RoutedEventArgs e) => _guard(() => Load(_filter, Today()));
    private void Refresh_Click(object sender, RoutedEventArgs e) => _guard(() => Load(_filter, _anchor));
    private void Back_Click(object sender, RoutedEventArgs e) => BackRequested?.Invoke(this, EventArgs.Empty);

    private void Move(int direction)
    {
        if (_overview is not { } overview)
            return;
        _guard(() =>
        {
            var start = overview.Period.From;
            var next = _filter == OverviewFilter.Month ? start.AddMonths(direction) : start.AddDays(7 * direction);
            Load(_filter, next);
        });
    }

    private void Csv_Click(object sender, RoutedEventArgs e) => Save(pdf: false);
    private void Pdf_Click(object sender, RoutedEventArgs e) => Save(pdf: true);

    private void Save(bool pdf) => _guard(() =>
    {
        if (_preview || _overview is not { } overview)
            return;
        var includeNotes = IncludeNotesBox.IsChecked == true;
        var extension = pdf ? "pdf" : "csv";
        var kind = extension.ToUpperInvariant();
        var file = new SaveFileDialog
        {
            Title = $"{kind}-Export speichern", Filter = $"{kind}-Datei (*.{extension})|*.{extension}", DefaultExt = $".{extension}",
            FileName = $"Arbeitszeit_{overview.Period.From:yyyy-MM-dd}_{overview.Period.Through:yyyy-MM-dd}.{extension}",
        };
        var owner = Window.GetWindow(this);
        if (file.ShowDialog(owner) != true)
            return;
        if (pdf)
            OverviewPdf.Write(file.FileName, overview, includeNotes);
        else
            OverviewCsv.Write(file.FileName, overview, includeNotes);
        MessageBox.Show(owner, $"Die {kind}-Datei wurde gespeichert.", "Arbeitszeitübersicht", MessageBoxButton.OK, MessageBoxImage.Information);
    });
}

public sealed record OverviewLegacyNote(string Text);
