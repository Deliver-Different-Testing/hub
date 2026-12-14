using Hub.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using NSubstitute;

namespace Hub.Tests.Services;

[Collection("EnvironmentVariables")]
public class CreditCardLinkValidatorTests : IDisposable
{
    private static readonly string Key = Convert.ToBase64String(new byte[32].Select((_, i) => (byte)(i + 1)).ToArray());
    private const string Host = "hub.cheetah.deliverdifferent.com";
    private readonly HashSet<string> _used = [];

    public CreditCardLinkValidatorTests() => Environment.SetEnvironmentVariable("CreditCardLinkKey", Key);

    public void Dispose()
    {
        GC.SuppressFinalize(this);
        Environment.SetEnvironmentVariable("CreditCardLinkKey", null);
    }

    private CreditCardLinkValidator Sut(bool require = true)
    {
        var store = Substitute.For<ICreditCardLinkNonceStore>();
        store.TryConsumeAsync(Arg.Any<string>(), Arg.Any<TimeSpan>()).Returns(call => _used.Add(call.Arg<string>()));
        var config = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["CreditCardLink:RequireToken"] = require.ToString() }).Build();
        return new CreditCardLinkValidator(store, config);
    }

    private static string Token(string host = Host, string tenant = "cheetah", int ttlSeconds = 300, string? key = null, string nonce = "n1") =>
        CreditCardLinkToken.Create(
            new CreditCardLinkToken.Payload(host, tenant, DateTimeOffset.UtcNow.AddSeconds(ttlSeconds).ToUnixTimeSeconds(), nonce),
            key ?? Key);

    private static DefaultHttpContext Http(string host = Host)
    {
        var context = new DefaultHttpContext();
        context.Request.Host = new HostString(host);
        return context;
    }

    [Fact]
    public async Task ValidToken_IsAcceptedOnce_ThenReplayRefused()
    {
        var sut = Sut();
        var token = Token();
        Assert.True(await sut.RedeemAsync(Http(), token));
        Assert.False(await sut.RedeemAsync(Http(), token));
    }

    [Fact]
    public async Task NoToken_IsRefused() => Assert.False(await Sut().RedeemAsync(Http(), null));

    [Fact]
    public async Task Expired_IsRefused() => Assert.False(await Sut().RedeemAsync(Http(), Token(ttlSeconds: -5)));

    [Fact]
    public async Task LongerLivedThanAllowed_IsRefused() => Assert.False(await Sut().RedeemAsync(Http(), Token(ttlSeconds: 3600)));

    [Fact]
    public async Task WrongSignature_IsRefused() =>
        Assert.False(await Sut().RedeemAsync(Http(), Token(key: Convert.ToBase64String(new byte[32]))));

    [Fact]
    public async Task OtherHost_IsRefused() =>
        Assert.False(await Sut().RedeemAsync(Http("hub.crisis.deliverdifferent.com"), Token()));

    [Fact]
    public async Task OtherTenantCode_IsRefused() =>
        Assert.False(await Sut().RedeemAsync(Http(), Token(tenant: "crisis")));

    [Fact]
    public async Task NoKeyConfigured_IsRefused()
    {
        Environment.SetEnvironmentVariable("CreditCardLinkKey", null);
        Assert.False(await Sut().RedeemAsync(Http(), Token()));
    }

    [Fact]
    public async Task RequireTokenOff_AllowsRollback() => Assert.True(await Sut(require: false).RedeemAsync(Http(), null));
}
