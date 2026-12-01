using System;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace TimeTracker;

public partial class TourCallout : UserControl
{
    private FrameworkElement? _anchor;
    private (double TipX, double TipY, double BaseX, double BaseY)? _pointer;

    public TourCallout() => InitializeComponent();

    public event EventHandler? BackRequested;
    public event EventHandler? NextRequested;
    public event EventHandler? SkipRequested;

    internal void ShowStep(FrameworkElement anchor, string heading, string description, bool canGoBack, bool last)
    {
        _anchor = anchor;
        Heading.Text = heading;
        Description.Text = description;
        Back.IsEnabled = canGoBack;
        Next.Content = last ? "Fertig" : "Weiter";
        Visibility = Visibility.Visible;
        Position();
        UIElementAutomationPeer.FromElement(Description)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    internal void FocusNext() => Next.Focus();

    internal void Dismiss()
    {
        Visibility = Visibility.Collapsed;
        _anchor = null;
    }

    private void Surface_LayoutUpdated(object? sender, EventArgs e) => Position();

    private void Position()
    {
        const double margin = 6;
        const double gap = 12;
        if (_anchor is not { IsVisible: true } anchor || !IsVisible || Surface.ActualWidth <= 2 * margin || Surface.ActualHeight <= 2 * margin)
            return;

        var width = Math.Min(415, Surface.ActualWidth - 2 * margin);
        if (Bubble.Width != width)
            Bubble.Width = width;
        Bubble.Measure(new Size(width, double.PositiveInfinity));
        var height = Bubble.DesiredSize.Height;
        var topLeft = anchor.TranslatePoint(new Point(0, 0), Surface);
        var radius = Marker.Width / 2;
        var markX = Math.Clamp(topLeft.X + anchor.ActualWidth - 2, radius, Surface.ActualWidth - radius);
        var markY = Math.Clamp(topLeft.Y + anchor.ActualHeight / 2, radius, Surface.ActualHeight - radius);
        Place(Marker, markX - radius, markY - radius);

        var below = Math.Max(topLeft.Y + anchor.ActualHeight + gap, markY + radius + gap);
        var above = Math.Min(topLeft.Y - gap, markY - radius - gap);
        var useBelow = below + height <= Surface.ActualHeight - margin || (above - height < margin && markY < Surface.ActualHeight / 2);
        var x = Math.Clamp(markX - width / 2, margin, Surface.ActualWidth - width - margin);
        var y = Math.Clamp(useBelow ? below : above - height, margin, Math.Max(margin, Surface.ActualHeight - height - margin));
        Place(Bubble, x, y);

        var tipY = useBelow ? markY + radius - 2 : markY - radius + 2;
        var baseY = useBelow ? y + 1 : y + height - 1;
        var baseX = Math.Clamp(markX, x + 18, x + width - 18);
        var pointer = (markX, tipY, baseX, baseY);
        if (_pointer != pointer)
        {
            _pointer = pointer;
            Pointer.Points = new PointCollection([new Point(markX, tipY), new Point(baseX - 8, baseY), new Point(baseX + 8, baseY)]);
        }
    }

    private static void Place(UIElement element, double x, double y)
    {
        if (Canvas.GetLeft(element) != x)
            Canvas.SetLeft(element, x);
        if (Canvas.GetTop(element) != y)
            Canvas.SetTop(element, y);
    }

    private void Back_Click(object sender, RoutedEventArgs e) => BackRequested?.Invoke(this, EventArgs.Empty);
    private void Next_Click(object sender, RoutedEventArgs e) => NextRequested?.Invoke(this, EventArgs.Empty);
    private void Skip_Click(object sender, RoutedEventArgs e) => SkipRequested?.Invoke(this, EventArgs.Empty);

    private void Bubble_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape)
            return;
        e.Handled = true;
        SkipRequested?.Invoke(this, EventArgs.Empty);
    }
}
