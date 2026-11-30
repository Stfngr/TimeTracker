using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using TimeTracker.Core;
using Forms = System.Windows.Forms;

namespace TimeTracker;

public partial class App : Application
{
    private Mutex? _instance;
    private bool _ownsInstance;
    private Forms.NotifyIcon? _tray;
    private Icon? _clockIcon;
    private Forms.ContextMenuStrip? _menu;
    private ResourceDictionary? _palette;
    private bool _darkMode;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            _instance = new Mutex(false, @"Local\TimeTracker.Arbeitszeit");
            try { _ownsInstance = _instance.WaitOne(0); }
            catch (AbandonedMutexException) { _ownsInstance = true; }
            if (!_ownsInstance)
            {
                if (!e.Args.Contains("--tray"))
                    MessageBox.Show("TimeTracker läuft bereits. Du findest ihn über das Uhrsymbol im Infobereich.", "TimeTracker");
                Shutdown();
                return;
            }

            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TimeTracker");
            Directory.CreateDirectory(folder);
            var store = new TimeStore(Path.Combine(folder, "arbeitszeit.sqlite"));
            ApplyTheme(store.DarkModeEnabled());
            var window = new MainWindow(store, new WorkCalendar(TimeZoneInfo.Local));
            MainWindow = window;
            CreateTray(window);
            if (!e.Args.Contains("--tray") || window.HasRecovery)
                window.ShowFromTray();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"TimeTracker konnte nicht gestartet werden.\n\n{ex.Message}", "TimeTracker", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    internal void ApplyTheme(bool darkMode)
    {
        if (_palette is not null && _darkMode == darkMode)
            return;

        var name = darkMode ? "Dark" : "Light";
        var palette = new ResourceDictionary
        {
            Source = new Uri($"/TimeTracker;component/Themes/{name}.xaml", UriKind.Relative),
        };
        var dictionaries = Resources.MergedDictionaries;
        if (_palette is null)
            dictionaries.Add(palette);
        else
            dictionaries[dictionaries.IndexOf(_palette)] = palette;
        _palette = palette;
        _darkMode = darkMode;
#pragma warning disable WPF0001 // WPF's Fluent theme switch is experimental in .NET 10.
        ThemeMode = darkMode ? ThemeMode.Dark : ThemeMode.Light;
#pragma warning restore WPF0001
        ApplyControlStyles();
    }

    private void ApplyControlStyles()
    {
        var fluent = Resources.MergedDictionaries.FirstOrDefault(dictionary => dictionary.Contains(typeof(Button)));
        // Extend the active theme instead of replacing its control templates with the classic ones.
        foreach (var key in new[] { "WindowOverrides", "ButtonOverrides", "TextBoxOverrides", "DatePickerOverrides", "CalendarTextOverrides" })
        {
            var custom = (Style)Resources[key];
            var type = custom.TargetType;
            var themed = new Style(type, fluent?[type] as Style);
            AddSetters(themed, custom);
            Resources[type] = themed;
        }
    }

    private static void AddSetters(Style target, Style source)
    {
        if (source.BasedOn is { } parent)
            AddSetters(target, parent);
        foreach (var setter in source.Setters)
            target.Setters.Add(setter);
    }

    private void CreateTray(MainWindow window)
    {
        _clockIcon = CreateClockIcon();
        _menu = new Forms.ContextMenuStrip();
        _menu.Items.Add("Öffnen", null, (_, _) => window.ShowFromTray());
        _menu.Items.Add(new Forms.ToolStripSeparator());
        _menu.Items.Add("Beenden", null, (_, _) =>
        {
            if (window.TryQuit())
                Shutdown();
        });
        _tray = new Forms.NotifyIcon { Icon = _clockIcon, Text = "TimeTracker – Arbeitszeit", ContextMenuStrip = _menu, Visible = true };
        _tray.MouseDoubleClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
                window.ShowFromTray();
        };
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        if (MainWindow is MainWindow window)
            window.EndWindowsSession();
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        _menu?.Dispose();
        _clockIcon?.Dispose();
        if (_ownsInstance)
            _instance?.ReleaseMutex();
        _instance?.Dispose();
        base.OnExit(e);
    }

    private static Icon CreateClockIcon()
    {
        var resource = GetResourceStream(new Uri("/TimeTracker;component/Assets/Clock.ico", UriKind.Relative));
        using var stream = resource.Stream;
        return new Icon(stream, 32, 32);
    }
}

internal static class WindowsStartup
{
    private const string RegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Entry = "TimeTracker";

    public static bool Enabled => Registry.CurrentUser.OpenSubKey(RegistryPath) is { } key && HasEntry(key);

    private static bool HasEntry(RegistryKey key)
    {
        using (key)
            return key.GetValue(Entry) is string;
    }

    public static void Set(bool enabled)
    {
        if (!enabled)
        {
            using var existing = Registry.CurrentUser.OpenSubKey(RegistryPath, writable: true);
            existing?.DeleteValue(Entry, throwOnMissingValue: false);
            return;
        }

        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Der Programmpfad wurde nicht gefunden.");
        var command = $"\"{exe}\"";
        if (Path.GetFileName(exe).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
            command += $" \"{typeof(App).Assembly.Location}\"";
        using var key = Registry.CurrentUser.CreateSubKey(RegistryPath);
        key.SetValue(Entry, $"{command} --tray");
    }
}
