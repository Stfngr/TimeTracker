using System;
using System.Diagnostics;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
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
    private bool _checking;

    public UpdateNotifications(TimeStore store, MainWindow window)
    {
        _window = window;
        _check = new ReleaseCheck(store, _http, TimeProvider.System);
        _timer = new DispatcherTimer(DispatcherPriority.Background, window.Dispatcher) { Interval = TimeSpan.FromMinutes(1) };
        _timer.Tick += Tick;
        _timer.Start();
        _ = PollAsync();
    }

    private void Tick(object? sender, EventArgs e) => _ = PollAsync();

    private async Task PollAsync()
    {
        if (_checking)
            return;

        _checking = true;
        var cancellation = _lifetime.Token;
        try
        {
            var latest = await _check.PollAsync(NetworkInterface.GetIsNetworkAvailable(), cancellation);
            if (!cancellation.IsCancellationRequested)
                _window.ShowUpdate(latest);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception ex) when (ex is SqliteException or NetworkInformationException)
        {
            Trace.TraceWarning($"TimeTracker konnte nicht nach Updates suchen: {ex.Message}");
        }
        finally
        {
            _checking = false;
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
