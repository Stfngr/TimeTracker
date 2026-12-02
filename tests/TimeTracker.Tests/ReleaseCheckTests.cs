using System.Net;
using TimeTracker.Core;
using Xunit;

namespace TimeTracker.Tests;

public sealed class ReleaseCheckTests
{
    private static readonly Version Latest = new(1, 6, 0);
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ChecksImmediatelyWhenOnlineAndPersistsTheTwelveHourLimit()
    {
        using var store = TimeStore.CreateInMemory();
        using var endpoint = new Endpoint();
        using var http = new HttpClient(endpoint);
        var clock = new Clock(Now);
        var first = new ReleaseCheck(store, http, clock);
        Assert.Equal(new ReleaseCheckResult(ReleaseCheckStatus.Checked, Latest), await first.PollAsync(true, CancellationToken.None));
        Assert.Equal(1, endpoint.Calls);

        var restarted = new ReleaseCheck(store, http, clock);
        clock.Now = Now.AddHours(12).AddTicks(-1);
        Assert.Equal(new ReleaseCheckResult(ReleaseCheckStatus.Cached, Latest), await restarted.PollAsync(true, CancellationToken.None));
        Assert.Equal(1, endpoint.Calls);
        clock.Now = Now.AddHours(12);
        endpoint.Body = """{"tag_name":"v1.10.0"}""";
        Assert.Equal(new ReleaseCheckResult(ReleaseCheckStatus.Checked, new Version(1, 10, 0)), await restarted.PollAsync(true, CancellationToken.None));
        Assert.Equal(2, endpoint.Calls);
    }

    [Fact]
    public async Task WaitsForConnectivityAndKeepsTheLastKnownReleaseOffline()
    {
        using var store = TimeStore.CreateInMemory();
        using var endpoint = new Endpoint();
        using var http = new HttpClient(endpoint);
        var clock = new Clock(Now);
        var check = new ReleaseCheck(store, http, clock);

        Assert.Equal(new ReleaseCheckResult(ReleaseCheckStatus.Offline, null), await check.PollAsync(false, CancellationToken.None));
        Assert.Equal(0, endpoint.Calls);
        Assert.Equal(new ReleaseCheckResult(ReleaseCheckStatus.Checked, Latest), await check.PollAsync(true, CancellationToken.None));
        clock.Now = Now.AddDays(1);
        Assert.Equal(new ReleaseCheckResult(ReleaseCheckStatus.Offline, Latest), await new ReleaseCheck(store, http, clock).PollAsync(false, CancellationToken.None));
        Assert.Equal(1, endpoint.Calls);
        Assert.Equal(new ReleaseCheckResult(ReleaseCheckStatus.Checked, Latest), await check.PollAsync(true, CancellationToken.None));
        Assert.Equal(2, endpoint.Calls);
    }

    [Fact]
    public async Task FailedAndThrottledRequestsDoNotEraseTheCacheOrCauseEarlyRetries()
    {
        using var store = TimeStore.CreateInMemory();
        using var endpoint = new Endpoint();
        using var http = new HttpClient(endpoint);
        var clock = new Clock(Now);
        var check = new ReleaseCheck(store, http, clock);
        Assert.Equal(new ReleaseCheckResult(ReleaseCheckStatus.Checked, Latest), await check.PollAsync(true, CancellationToken.None));

        clock.Now = Now.AddHours(12);
        endpoint.Fail = true;
        Assert.Equal(new ReleaseCheckResult(ReleaseCheckStatus.Unavailable, Latest), await check.PollAsync(true, CancellationToken.None));
        Assert.Equal(new ReleaseCheckResult(ReleaseCheckStatus.Cached, Latest), await new ReleaseCheck(store, http, clock).PollAsync(true, CancellationToken.None));
        Assert.Equal(2, endpoint.Calls);

        clock.Now = Now.AddHours(24);
        endpoint.Fail = false;
        endpoint.Status = HttpStatusCode.TooManyRequests;
        Assert.Equal(new ReleaseCheckResult(ReleaseCheckStatus.Unavailable, Latest), await check.PollAsync(true, CancellationToken.None));
        Assert.Equal(3, endpoint.Calls);
    }

    [Fact]
    public async Task ManualCheckBypassesTheCacheAndRestartsTheAutomaticInterval()
    {
        using var store = TimeStore.CreateInMemory();
        using var endpoint = new Endpoint();
        using var http = new HttpClient(endpoint);
        var clock = new Clock(Now);
        var check = new ReleaseCheck(store, http, clock);
        Assert.Equal(new ReleaseCheckResult(ReleaseCheckStatus.Checked, Latest), await check.PollAsync(true, CancellationToken.None));

        clock.Now = Now.AddHours(1);
        endpoint.Body = """{"tag_name":"v1.6.1"}""";
        Assert.Equal(new ReleaseCheckResult(ReleaseCheckStatus.Cached, Latest), await check.PollAsync(true, CancellationToken.None));
        Assert.Equal(1, endpoint.Calls);
        var newVersion = new Version(1, 6, 1);
        Assert.Equal(new ReleaseCheckResult(ReleaseCheckStatus.Checked, newVersion), await check.CheckNowAsync(true, CancellationToken.None));
        Assert.Equal(2, endpoint.Calls);

        var restarted = new ReleaseCheck(store, http, clock);
        clock.Now = Now.AddHours(12);
        Assert.Equal(new ReleaseCheckResult(ReleaseCheckStatus.Cached, newVersion), await restarted.PollAsync(true, CancellationToken.None));
        Assert.Equal(2, endpoint.Calls);
        clock.Now = Now.AddHours(13);
        Assert.Equal(new ReleaseCheckResult(ReleaseCheckStatus.Checked, newVersion), await restarted.PollAsync(true, CancellationToken.None));
        Assert.Equal(3, endpoint.Calls);
    }

    [Fact]
    public async Task ManualCheckReportsOfflineOrFailureWithoutDiscardingCachedVersion()
    {
        using var store = TimeStore.CreateInMemory();
        using var endpoint = new Endpoint();
        using var http = new HttpClient(endpoint);
        var clock = new Clock(Now);
        var check = new ReleaseCheck(store, http, clock);
        Assert.Equal(new ReleaseCheckResult(ReleaseCheckStatus.Checked, Latest), await check.PollAsync(true, CancellationToken.None));

        clock.Now = Now.AddHours(12);
        Assert.Equal(new ReleaseCheckResult(ReleaseCheckStatus.Offline, Latest), await check.CheckNowAsync(false, CancellationToken.None));
        Assert.Equal(1, endpoint.Calls);
        endpoint.Status = HttpStatusCode.ServiceUnavailable;
        Assert.Equal(new ReleaseCheckResult(ReleaseCheckStatus.Unavailable, Latest), await check.CheckNowAsync(true, CancellationToken.None));
        Assert.Equal(new ReleaseCheckResult(ReleaseCheckStatus.Cached, Latest), await check.PollAsync(true, CancellationToken.None));
        Assert.Equal(2, endpoint.Calls);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{\"tag_name\":42}")]
    [InlineData("{\"tag_name\":\"1.6.0\"}")]
    [InlineData("{\"tag_name\":\"v1.6.0.0\"}")]
    [InlineData("{\"tag_name\":\"v1.6.0-rc.1\"}")]
    [InlineData("{\"tag_name\":\"v1.6.0\",\"prerelease\":true}")]
    [InlineData("{\"tag_name\":\"v1.6.0\",\"draft\":true}")]
    public async Task IgnoresMalformedOrUnpublishedVersions(string body)
    {
        using var store = TimeStore.CreateInMemory();
        using var endpoint = new Endpoint { Body = body };
        using var http = new HttpClient(endpoint);
        var check = new ReleaseCheck(store, http, new Clock(Now));
        Assert.Equal(new ReleaseCheckResult(ReleaseCheckStatus.Unavailable, null), await check.CheckNowAsync(true, CancellationToken.None));
        Assert.Equal(1, endpoint.Calls);
    }

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Endpoint : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public string Body { get; set; } = """{"tag_name":"v1.6.0","draft":false,"prerelease":false}""";
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public bool Fail { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Assert.Equal("https://api.github.com/repos/Stfngr/TimeTracker/releases/latest", request.RequestUri!.AbsoluteUri);
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Null(request.Headers.Authorization);
            Assert.Contains("TimeTracker", request.Headers.UserAgent.ToString());
            if (Fail)
                throw new HttpRequestException("Simulierter Verbindungsabbruch");
            return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(Body) });
        }
    }
}
