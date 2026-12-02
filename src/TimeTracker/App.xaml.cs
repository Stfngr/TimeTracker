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
    private AppTheme _theme;
    private TimeStore? _store;
    private UpdateNotifications? _updates;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            if (IsTourPreview(e.Args))
            {
                StartTourPreview();
                return;
            }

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
            _store = new TimeStore(Path.Combine(folder, "arbeitszeit.sqlite"));
            ApplyTheme(_store.GetTheme());
            using var preferences = Registry.CurrentUser.OpenSubKey(@"Software\TimeTracker");
            Version.TryParse(preferences?.GetValue("TourUpgradeBaseline") as string, out var baseline);
            var window = new MainWindow(_store, new WorkCalendar(TimeZoneInfo.Local), previousInstalledVersion: baseline);
            MainWindow = window;
            CreateTray(window);
            if (!e.Args.Contains("--tray"))
                window.ShowFromTray();
            _updates = new UpdateNotifications(_store, window);
            window.CheckForUpdates = _updates.CheckNowAsync;
        }
        catch (Exception ex)
        {
            MessageBox.Show($"TimeTracker konnte nicht gestartet werden.\n\n{ex.Message}", "TimeTracker", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private static bool IsTourPreview(string[] args)
    {
#if TOUR_PREVIEW
        return true;
#else
        return args.Contains("--tour-preview");
#endif
    }

    private void StartTourPreview()
    {
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        _store = TimeStore.CreateInMemory();
        var now = DateTimeOffset.UtcNow;
        var calendar = new WorkCalendar(TimeZoneInfo.Local);
        var todayStart = calendar.StartOf(calendar.DayOf(now));
        if (now - todayStart >= TimeSpan.FromMinutes(30))
        {
            var demoStart = now - TimeSpan.FromMinutes(Math.Min(115, (now - todayStart).TotalMinutes));
            _store.Save(null, demoStart, now.AddMinutes(-15), "Beispiel: Projektplanung");
        }
        _store.Save(null, todayStart.AddHours(-8), todayStart.AddHours(-6), "Beispiel: Teammeeting");
        ApplyTheme(AppTheme.Light);
        var window = new MainWindow(_store, calendar, preview: true);
        MainWindow = window;
        window.ShowFromTray();
    }

    internal void ApplyTheme(AppTheme theme)
    {
        if (_palette is not null && _theme == theme)
            return;

        var palette = new ResourceDictionary
        {
            Source = new Uri($"/TimeTracker;component/Themes/{theme}.xaml", UriKind.Relative),
        };
        var dictionaries = Resources.MergedDictionaries;
        if (_palette is null)
            dictionaries.Add(palette);
        else
            dictionaries[dictionaries.IndexOf(_palette)] = palette;
        _palette = palette;
        _theme = theme;
#pragma warning disable WPF0001 // WPF's Fluent theme switch is experimental in .NET 10.
        ThemeMode = theme == AppTheme.Dark ? ThemeMode.Dark : ThemeMode.Light;
#pragma warning restore WPF0001
        ApplyControlStyles();

        var buttons = (Style)Resources[typeof(Button)];
        if (theme is AppTheme.Noser or AppTheme.ZeroEightEins)
        {
            var primary = new Style(typeof(Button), buttons);
            foreach (var trigger in ((Style)Resources["BrandedPrimaryActionOverrides"]).Triggers)
                primary.Triggers.Add(trigger);
            buttons = primary;
        }
        Resources["PrimaryActionButtonStyle"] = buttons;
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
        _updates?.Dispose();
        _tray?.Dispose();
        _menu?.Dispose();
        _clockIcon?.Dispose();
        if (_ownsInstance)
            _instance?.ReleaseMutex();
        _instance?.Dispose();
        _store?.Dispose();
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
            command += $" \"{Path.Combine(AppContext.BaseDirectory, "TimeTracker.dll")}\"";
        using var key = Registry.CurrentUser.CreateSubKey(RegistryPath);
        key.SetValue(Entry, command);
    }
}
