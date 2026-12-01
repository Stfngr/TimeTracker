using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace TimeTracker;

public sealed class HelpBadge : Button
{
    public string Topic { get; set; } = "";
    public string Explanation { get; set; } = "";
    public string Group { get; set; } = "";

    public HelpBadge()
    {
        Content = "ⓘ";
        Width = 26;
        Height = 26;
        Padding = new Thickness(0);
        Margin = new Thickness(3, 0, 0, 0);
        VerticalAlignment = VerticalAlignment.Center;
        Loaded += (_, _) =>
        {
            ToolTip = new TextBlock { Text = Explanation, TextWrapping = TextWrapping.Wrap, MaxWidth = 300 };
            AutomationProperties.SetName(this, $"Hilfe: {Topic}");
            AutomationProperties.SetHelpText(this, Explanation);
        };
    }

    internal void Highlight(bool active)
    {
        FontWeight = active ? FontWeights.Bold : FontWeights.Normal;
        if (active)
            SetResourceReference(BorderBrushProperty, "Accent");
        else
            ClearValue(BorderBrushProperty);
        BorderThickness = new Thickness(active ? 2 : 1);
    }

    protected override void OnClick()
    {
        base.OnClick();
        var owner = Window.GetWindow(this);
        MessageBox.Show(owner, Explanation, Topic, MessageBoxButton.OK, MessageBoxImage.Information);
    }
}
