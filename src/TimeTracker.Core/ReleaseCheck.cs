using System.Net.Http.Headers;
using System.Text.Json;

namespace TimeTracker.Core;

public sealed class ReleaseCheck(TimeStore store, HttpClient http, TimeProvider clock)
{
    public const string ReleasesPage = "https://github.com/Stfngr/TimeTracker/releases/latest";
    private const string LatestReleaseApi = "https://api.github.com/repos/Stfngr/TimeTracker/releases/latest";
    private static readonly TimeSpan Interval = TimeSpan.FromHours(12);
    private ReleaseCheckState? _state;

    public Task<ReleaseCheckResult> PollAsync(bool networkAvailable, CancellationToken cancellationToken) =>
        CheckAsync(networkAvailable, manual: false, cancellationToken);

    public Task<ReleaseCheckResult> CheckNowAsync(bool networkAvailable, CancellationToken cancellationToken) =>
        CheckAsync(networkAvailable, manual: true, cancellationToken);

    // The caller serializes checks. Count every request toward the automatic interval, even if it fails.
    private async Task<ReleaseCheckResult> CheckAsync(bool networkAvailable, bool manual, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var state = _state ??= store.ReadReleaseCheck();
        if (!networkAvailable)
            return new(ReleaseCheckStatus.Offline, state.LatestVersion);

        var now = clock.GetUtcNow();
        if (!manual && state.LastAttempt is { } last && now - last < Interval)
            return new(ReleaseCheckStatus.Cached, state.LatestVersion);

        store.WriteReleaseAttempt(now);
        _state = state with { LastAttempt = now };
        var latest = await FetchLatestAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (latest is null)
            return new(ReleaseCheckStatus.Unavailable, state.LatestVersion);

        store.WriteLatestReleaseVersion(latest);
        _state = _state with { LatestVersion = latest };
        return new(ReleaseCheckStatus.Checked, latest);
    }

    private async Task<Version?> FetchLatestAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApi);
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("TimeTracker", null));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return null;

            await using var body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var json = await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken).ConfigureAwait(false);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                (root.TryGetProperty("prerelease", out var prerelease) && prerelease.ValueKind == JsonValueKind.True) ||
                (root.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True) ||
                !root.TryGetProperty("tag_name", out var tag) || tag.ValueKind != JsonValueKind.String)
                return null;

            var name = tag.GetString();
            return name is { Length: > 1 } && name[0] == 'v' && Version.TryParse(name.AsSpan(1), out var version) &&
                version.Build >= 0 && version.Revision < 0 && name == $"v{version}" ? version : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException ||
            ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            // Offline transitions, throttling and invalid responses don't disturb tracking.
            return null;
        }
    }
}

public enum ReleaseCheckStatus { Cached, Offline, Unavailable, Checked }

public sealed record ReleaseCheckResult(ReleaseCheckStatus Status, Version? LatestVersion);

internal sealed record ReleaseCheckState(DateTimeOffset? LastAttempt, Version? LatestVersion);
