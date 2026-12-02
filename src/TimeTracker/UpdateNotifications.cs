using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Data.Sqlite;
using TimeTracker.Core;

namespace TimeTracker;

internal sealed class UpdateNotifications : IDisposable
{
    private readonly HttpClient _http = new()
    {
        Timeout = TimeSpan.FromSeconds(10),
        MaxResponseContentBufferSize = 1024 * 1024,
    };
    private readonly CancellationTokenSource _lifetime = new();
    private readonly DispatcherTimer _timer;
    private readonly ReleaseCheck _check;
    private readonly MainWindow _window;
    private Task<ReleaseCheckResult>? _pending;

    public UpdateNotifications(TimeStore store, MainWindow window)
    {
        _window = window;
        _check = new ReleaseCheck(store, _http, TimeProvider.System);
        _timer = new DispatcherTimer(DispatcherPriority.Background, window.Dispatcher) { Interval = TimeSpan.FromMinutes(1) };
        _timer.Tick += Tick;
        _timer.Start();
        _ = StartCheck(manual: false);
    }

    private void Tick(object? sender, EventArgs e) => _ = StartCheck(manual: false);

    public Task<ReleaseCheckResult> CheckNowAsync() => StartCheck(manual: true);

    // Both callers run on the dispatcher. A manual click can join an already running automatic request.
    private Task<ReleaseCheckResult> StartCheck(bool manual) =>
        _pending is { IsCompleted: false } pending ? pending : (_pending = RunCheckAsync(manual));

    private async Task<ReleaseCheckResult> RunCheckAsync(bool manual)
    {
        var cancellation = _lifetime.Token;
        try
        {
            var online = NetworkInterface.GetIsNetworkAvailable();
            var result = await (manual ? _check.CheckNowAsync(online, cancellation) : _check.PollAsync(online, cancellation));
            if (!cancellation.IsCancellationRequested)
                _window.ShowUpdate(result.LatestVersion);
            return result;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception ex) when (ex is SqliteException or NetworkInformationException)
        {
            Trace.TraceWarning($"TimeTracker konnte nicht nach Updates suchen: {ex.Message}");
        }
        return new(ReleaseCheckStatus.Unavailable, null);
    }

    internal static void OpenReleasePage(Window owner)
    {
        try
        {
            Process.Start(new ProcessStartInfo(ReleaseCheck.ReleasesPage) { UseShellExecute = true });
        }
        catch (Win32Exception ex)
        {
            MessageBox.Show(owner, $"Der Browser konnte nicht geöffnet werden.\n\n{ex.Message}", "TimeTracker",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    public void Dispose()
    {
        _timer.Stop();
        _timer.Tick -= Tick;
        _lifetime.Cancel();
        _http.Dispose();
        _lifetime.Dispose();
    }
}
