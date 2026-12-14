using Hub.Features.AgentAccess.Keys;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.Tokens;

namespace Hub.Features.ApiKeys;

/// <summary>
/// Opt-in asymmetric (RS256) signing of API keys with this Hub's own agent-access signing key, which is per deployment
/// and so per tenant. Off by default: HS256 with the shared JWTSecretKey keeps working until verifiers read the JWKS.
/// </summary>
public static class ApiKeySigning
{
    public const string AsymmetricSetting = "ApiKeyAsymmetricSigning";
    public const string OmitConnectionSetting = "ApiKeyOmitConnectionClaim";

    public static bool AsymmetricEnabled => IsOn(AsymmetricSetting);

    public static bool OmitConnection => IsOn(OmitConnectionSetting);

    /// <summary>The signing key to use now, or null when asymmetric signing is off or the keys are not persistent and identified.</summary>
    public static RsaSecurityKey? SigningKey(AgentAccessKeyHolder? holder) =>
        AsymmetricEnabled && holder is { Persistent: true } && holder.Keys.Signing is { KeyId.Length: > 0 } key ? key : null;

    /// <summary>Public halves of every signing key, current and previous, so keys can rotate without invalidating issued tokens.</summary>
    public static JsonWebKeySet PublicJwks(AgentAccessKeyHolder holder)
    {
        var set = new JsonWebKeySet();
        foreach (var key in holder.Keys.SigningKeys)
        {
            var parameters = key.Rsa?.ExportParameters(false) ?? key.Parameters;
            set.Keys.Add(new JsonWebKey
            {
                Kty = JsonWebAlgorithmsKeyTypes.RSA,
                Use = "sig",
                Alg = SecurityAlgorithms.RsaSha256,
                Kid = key.KeyId,
                N = Base64UrlEncoder.Encode(parameters.Modulus),
                E = Base64UrlEncoder.Encode(parameters.Exponent)
            });
        }

        return set;
    }

    private static bool IsOn(string name) =>
        string.Equals(Environment.GetEnvironmentVariable(name), "true", StringComparison.OrdinalIgnoreCase);
}

[AllowAnonymous]
[Route(".well-known/api-key-jwks")]
public sealed class ApiKeyJwksController(AgentAccessKeyHolder keys) : Controller
{
    [HttpGet]
    public IActionResult Get() =>
        ApiKeySigning.SigningKey(keys) is null
            ? NotFound()
            : Content(System.Text.Json.JsonSerializer.Serialize(new
            {
                keys = ApiKeySigning.PublicJwks(keys).Keys.Select(k => new { kty = k.Kty, use = k.Use, alg = k.Alg, kid = k.Kid, n = k.N, e = k.E })
            }), "application/json");
}
