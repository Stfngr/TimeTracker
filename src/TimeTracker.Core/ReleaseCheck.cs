using System.Net.Http.Headers;
using System.Text.Json;

namespace TimeTracker.Core;

public sealed class ReleaseCheck(TimeStore store, HttpClient http, TimeProvider clock)
{
    public const string ReleasesPage = "https://github.com/Stfngr/TimeTracker/releases/latest";
    private const string LatestReleaseApi = "https://api.github.com/repos/Stfngr/TimeTracker/releases/latest";
    private static readonly TimeSpan Interval = TimeSpan.FromHours(12);
    private ReleaseCheckState? _state;

    // The caller serializes polling. Cache failed attempts too, so restarting cannot trigger extra requests.
    public async Task<Version?> PollAsync(bool networkAvailable, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var state = _state ??= store.ReadReleaseCheck();
        var now = clock.GetUtcNow();
        if (!networkAvailable || (state.LastAttempt is { } last && now - last < Interval))
            return state.LatestVersion;

        store.WriteReleaseAttempt(now);
        _state = state with { LastAttempt = now };
        var latest = await FetchLatestAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (latest is null)
            return state.LatestVersion;

        store.WriteLatestReleaseVersion(latest);
        _state = _state with { LatestVersion = latest };
        return latest;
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

internal sealed record ReleaseCheckState(DateTimeOffset? LastAttempt, Version? LatestVersion);
