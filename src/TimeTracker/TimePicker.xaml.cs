using System;
using System.Globalization;
using System.Linq;
using System.Windows.Controls;

namespace TimeTracker;

public partial class TimePicker : UserControl
{
    private static readonly string[] Minutes = Enumerable.Range(0, 60)
        .Select(value => value.ToString("00", CultureInfo.InvariantCulture)).ToArray();

    public TimePicker()
    {
        InitializeComponent();
        HoursBox.ItemsSource = Minutes[..24];
        MinutesBox.ItemsSource = Minutes;
    }

    public TimeOnly? SelectedTime
    {
        get => HoursBox.SelectedIndex >= 0 && MinutesBox.SelectedIndex >= 0
            ? new TimeOnly(HoursBox.SelectedIndex, MinutesBox.SelectedIndex)
            : null;
        set
        {
            HoursBox.SelectedIndex = value?.Hour ?? -1;
            MinutesBox.SelectedIndex = value?.Minute ?? -1;
        }
    }

    public void FocusHours() => HoursBox.Focus();
}
