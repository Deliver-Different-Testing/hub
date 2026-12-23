using System.Security.Claims;
using Hub.Features.AgentAccess.Gate;
using Hub.Features.AgentAccess.Keys;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Hub.Features.ChatToken;

public sealed record ChatTokenResult(string Token, DateTime ExpiresAtUtc);

/// <summary>
/// Signs the chat token with the same persistent RS256 key the agent access issuer already publishes at /.well-known/jwks, so
/// Mc.Chat verifies it through that issuer's OpenID configuration with no new key to distribute. Claims: iss, aud, sub (the Hub
/// user), tenant_id (the tenant the user is signed in to), name, email, jti, iat, nbf, exp.
/// </summary>
public sealed class ChatTokenMinter(AgentAccessKeyHolder keys, AgentAccessIssuer issuer, ChatTokenOptions options, TimeProvider clock)
{
    /// <summary>Null when the user has no id or current tenant, or when the signing keys are not persistent (an ephemeral key could not be verified after a restart).</summary>
    public ChatTokenResult? Mint(ClaimsPrincipal user)
    {
        if (issuer.Value is not { } iss || !keys.Persistent)
        {
            return null;
        }

        var userId = user.FindFirst("UserID")?.Value;
        if (string.IsNullOrWhiteSpace(userId) || !int.TryParse(user.FindFirst("CurrentTenantID")?.Value, out var tenantId) || tenantId <= 0)
        {
            return null;
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var expires = now.AddMinutes(options.EffectiveLifetimeMinutes);
        var name = string.Join(' ', new[] { user.FindFirst("FirstName")?.Value, user.FindFirst("Surname")?.Value }
            .Select(p => p?.Trim()).Where(p => !string.IsNullOrEmpty(p)));
        var claims = new Dictionary<string, object>
        {
            ["sub"] = userId,
            ["tenant_id"] = tenantId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["name"] = name,
            ["email"] = user.Identity?.Name ?? string.Empty,
            ["jti"] = Guid.NewGuid().ToString("N")
        };

        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = iss.AbsoluteUri.TrimEnd('/'),
            Audience = options.Audience,
            IssuedAt = now,
            NotBefore = now,
            Expires = expires,
            Claims = claims,
            SigningCredentials = new SigningCredentials(keys.Keys.Signing, SecurityAlgorithms.RsaSha256)
        });
        return new ChatTokenResult(token, expires);
    }
}
