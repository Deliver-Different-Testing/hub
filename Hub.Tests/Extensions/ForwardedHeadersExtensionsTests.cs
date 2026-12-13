using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using System.Net;
using Hub.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;

namespace Hub.Tests.Extensions;

public class ForwardedHeadersExtensionsTests
{
    private static async Task<string> SeenAsync(IPAddress remote, string? trusted)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(
            trusted is null ? [] : new Dictionary<string, string?> { ["Forwarded:TrustedNetworks:0"] = trusted }).Build();
        var host = new HostBuilder().ConfigureWebHost(web => web.UseTestServer().Configure(app =>
        {
            app.Use((c, next) => { c.Connection.RemoteIpAddress = remote; return next(); });
            app.UseIngressForwardedHeaders(config);
            app.Run(c => c.Response.WriteAsync($"{c.Connection.RemoteIpAddress}|{c.Request.Scheme}"));
        }));
        using var started = await host.StartAsync(TestContext.Current.CancellationToken);
        var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.Add("X-Forwarded-For", "198.51.100.9, 10.0.0.5");
        request.Headers.Add("X-Forwarded-Proto", "https");
        var response = await started.GetTestClient().SendAsync(request, TestContext.Current.CancellationToken);
        return await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task TrustedSource_ForwardedForIsHonouredWithLimitOne()
    {
        Assert.Equal("10.0.0.5|https", await SeenAsync(IPAddress.Parse("10.0.1.7"), "10.0.0.0/16"));
    }

    [Fact]
    public async Task UntrustedSource_ForwardedHeadersAreIgnored()
    {
        Assert.Equal("203.0.113.9|http", await SeenAsync(IPAddress.Parse("203.0.113.9"), "10.0.0.0/16"));
    }

    [Fact]
    public async Task NoTrustedNetworks_ForwardedForIgnoredButProtoKept()
    {
        Assert.Equal("203.0.113.9|https", await SeenAsync(IPAddress.Parse("203.0.113.9"), null));
    }
}
