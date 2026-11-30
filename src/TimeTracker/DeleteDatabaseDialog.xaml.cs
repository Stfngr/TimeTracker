using System;
using System.Windows;
using System.Windows.Controls;

namespace TimeTracker;

public partial class DeleteDatabaseDialog : Window
{
    public DeleteDatabaseDialog()
    {
        InitializeComponent();
        Loaded += (_, _) => CancelButton.Focus();
    }

    private bool IsConfirmed => string.Equals(ConfirmationBox.Text, "LÖSCHEN", StringComparison.Ordinal);

    private void Confirmation_Changed(object sender, TextChangedEventArgs e) => DeleteButton.IsEnabled = IsConfirmed;

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (IsConfirmed)
            DialogResult = true;
    }
}
