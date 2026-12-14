using Microsoft.Extensions.Hosting;
using System.Net;
using Hub.Features.RateLimiting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Hub.Tests.Features.RateLimiting;

public class HubRateLimitingTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public void Ipv6_IsKeyedByItsSlash64()
    {
        Assert.Equal(
            HubRateLimiting.NormaliseAddress(IPAddress.Parse("2001:db8:1:2:aaaa::1")),
            HubRateLimiting.NormaliseAddress(IPAddress.Parse("2001:db8:1:2:bbbb::9")));
        Assert.NotEqual(
            HubRateLimiting.NormaliseAddress(IPAddress.Parse("2001:db8:1:2::1")),
            HubRateLimiting.NormaliseAddress(IPAddress.Parse("2001:db8:1:3::1")));
        Assert.Equal("10.0.0.1", HubRateLimiting.NormaliseAddress(IPAddress.Parse("::ffff:10.0.0.1")));
    }

    [Fact]
    public void PerEmailLimit_BlocksThatEmailOnly()
    {
        var clock = new Clock();
        var sut = new AuthAttemptLimiter(clock);
        var window = HubRateLimiting.LoginWindow;
        for (var i = 0; i < HubRateLimiting.LoginPerEmail; i++) sut.Record("login", "A@x.com", window);

        Assert.NotNull(sut.RetryAfter("login", "a@x.com ", HubRateLimiting.LoginPerEmail, window));
        Assert.Null(sut.RetryAfter("login", "b@x.com", HubRateLimiting.LoginPerEmail, window));

        clock.Now += window + TimeSpan.FromSeconds(1);
        Assert.Null(sut.RetryAfter("login", "a@x.com", HubRateLimiting.LoginPerEmail, window));
    }

    [Fact]
    public void OversizeKeys_AreCountedWithoutBeingStored()
    {
        var sut = new AuthAttemptLimiter(new Clock());
        var huge = new string('a', 5_000_000);
        for (var i = 0; i < 3; i++) sut.Record("reset-code", huge, HubRateLimiting.ResetWindow);

        Assert.NotNull(sut.RetryAfter("reset-code", huge, 3, HubRateLimiting.ResetWindow));
        Assert.Null(sut.RetryAfter("reset-code", huge + "b", 3, HubRateLimiting.ResetWindow));
    }

    [Fact]
    public void EntryCount_IsCapped_AndABlockedKeySurvivesAFlood()
    {
        var sut = new AuthAttemptLimiter(new Clock(), maxEntries: 100);
        var window = HubRateLimiting.LoginWindow;
        for (var i = 0; i < 5; i++) sut.Record("login", "victim@x.com", window);
        for (var i = 0; i < 1_000; i++) sut.Record("login", "flood" + i, window);

        Assert.True(sut.EntryCount <= 100);
        Assert.NotNull(sut.RetryAfter("login", "victim@x.com", 5, window));
    }

    [Fact]
    public void Reset_ClearsTheCount()
    {
        var sut = new AuthAttemptLimiter(new Clock());
        for (var i = 0; i < 5; i++) sut.Record("login", "a@x.com", HubRateLimiting.LoginWindow);
        sut.Reset("login", "a@x.com");
        Assert.Null(sut.RetryAfter("login", "a@x.com", 1, HubRateLimiting.LoginWindow));
    }

    private static async Task<TestServer> ServerAsync(IPAddress remote)
    {
        var host = new HostBuilder().ConfigureWebHost(web => web
            .UseTestServer()
            .ConfigureServices(s => { s.AddRouting(); s.AddRateLimiter(HubRateLimiting.Configure); })
            .Configure(app =>
            {
                app.Use((context, next) => { context.Connection.RemoteIpAddress = remote; return next(); });
                app.UseRouting();
                app.UseRateLimiter();
                app.UseEndpoints(e =>
                {
                    e.MapGet("/auth", () => "ok").RequireRateLimiting("auth");
                    e.MapGet("/api", () => "ok").RequireRateLimiting("api");
                });
            }));
        var built = await host.StartAsync(TestContext.Current.CancellationToken);
        return (TestServer)built.GetTestServer();
    }

    [Fact]
    public async Task AuthPolicy_Returns429WithRetryAfter_PerIp_AndOtherIpsAreUnaffected()
    {
        using var server = await ServerAsync(IPAddress.Parse("203.0.113.5"));
        var client = server.CreateClient();
        for (var i = 0; i < HubRateLimiting.AuthPerIpPerMinute; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/auth", TestContext.Current.CancellationToken)).StatusCode);
        }

        var limited = await client.GetAsync("/auth", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.True(limited.Headers.TryGetValues("Retry-After", out var retry) && int.Parse(retry.Single()) >= 1);

        using var other = await ServerAsync(IPAddress.Parse("203.0.113.6"));
        Assert.Equal(HttpStatusCode.OK, (await other.CreateClient().GetAsync("/auth", TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task ApiPolicy_LimitsEachKeyOnItsOwn()
    {
        using var server = await ServerAsync(IPAddress.Parse("10.1.1.1"));
        var client = server.CreateClient();
        HttpRequestMessage Req(string key)
        {
            var r = new HttpRequestMessage(HttpMethod.Get, "/api");
            r.Headers.Add("X-Api-Key", key);
            return r;
        }

        for (var i = 0; i < HubRateLimiting.ApiPerKeyPerMinute; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Req("k1"), TestContext.Current.CancellationToken)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.SendAsync(Req("k1"), TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Req("k2"), TestContext.Current.CancellationToken)).StatusCode);
    }
}
