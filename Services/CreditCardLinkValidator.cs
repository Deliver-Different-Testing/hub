using Serilog;
using StackExchange.Redis;

namespace Hub.Services;

public interface ICreditCardLinkNonceStore
{
    /// <summary>True the first time a nonce is presented, false on every replay.</summary>
    Task<bool> TryConsumeAsync(string nonce, TimeSpan lifetime);
}

public sealed class RedisCreditCardLinkNonceStore(IConnectionMultiplexer redis) : ICreditCardLinkNonceStore
{
    public Task<bool> TryConsumeAsync(string nonce, TimeSpan lifetime) =>
        redis.GetDatabase().StringSetAsync($"hub:creditcard-link:{nonce}", "1", lifetime, When.NotExists);
}

public interface ICreditCardLinkValidator
{
    /// <summary>True when the request may continue to the credit-card sign-in. Every refusal is logged without the token.</summary>
    Task<bool> RedeemAsync(HttpContext httpContext, string? token);
}

public sealed class CreditCardLinkValidator(
    ICreditCardLinkNonceStore nonces, IConfiguration configuration, TimeProvider? clock = null) : ICreditCardLinkValidator
{
    public const string RequireTokenSetting = "CreditCardLink:RequireToken";

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public async Task<bool> RedeemAsync(HttpContext httpContext, string? token)
    {
        if (!configuration.GetValue(RequireTokenSetting, true))
        {
            Log.Warning("Credit card link: token not required ({Setting} is off); this is a transition path", RequireTokenSetting);
            return true;
        }

        var payload = CreditCardLinkToken.Read(token, Environment.GetEnvironmentVariable("CreditCardLinkKey") ?? string.Empty);
        if (payload is null || string.IsNullOrEmpty(payload.Nonce))
        {
            Log.Warning("Credit card link: token missing, unsigned or invalid, or CreditCardLinkKey not set");
            return false;
        }

        var now = _clock.GetUtcNow();
        if (payload.ExpiresAt < now.ToUnixTimeSeconds() || payload.ExpiresAt > (now + CreditCardLinkToken.MaxLifetime).ToUnixTimeSeconds())
        {
            Log.Warning("Credit card link: token expired or longer-lived than allowed");
            return false;
        }

        var host = httpContext.Request.Host.Host;
        var hostTenant = AccountService.ExtractTenantFromHost(host);
        if (!string.Equals(payload.Host, host, StringComparison.OrdinalIgnoreCase)
            || (hostTenant is not null && !string.Equals(payload.Tenant, hostTenant, StringComparison.OrdinalIgnoreCase)))
        {
            Log.Warning("Credit card link: token host {TokenHost}/{TokenTenant} does not match request host {Host}",
                payload.Host, payload.Tenant, host);
            return false;
        }

        if (!await nonces.TryConsumeAsync(payload.Nonce, CreditCardLinkToken.MaxLifetime))
        {
            Log.Warning("Credit card link: token already used");
            return false;
        }

        return true;
    }
}
