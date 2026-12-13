using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.IdentityModel.Tokens;

namespace Hub.Services;

/// <summary>
/// The short-lived, single-use token that /Account/CreditCard now requires. Same shape as <see cref="CourierAppToken"/>:
/// <c>base64url(json) "." base64url(HMAC-SHA256(key, base64url(json)))</c> with the base64 <c>CreditCardLinkKey</c>.
/// Bound to one Hub host and tenant code, and carries a nonce the redeemer consumes once.
/// </summary>
public static class CreditCardLinkToken
{
    public static readonly TimeSpan MaxLifetime = TimeSpan.FromMinutes(15);

    public sealed record Payload(string Host, string Tenant, long ExpiresAt, string Nonce);

    public static string Create(Payload payload, string base64Key)
    {
        var body = Base64UrlEncoder.Encode(JsonSerializer.SerializeToUtf8Bytes(payload));
        return body + "." + Base64UrlEncoder.Encode(Sign(body, base64Key));
    }

    public static Payload? Read(string? token, string base64Key)
    {
        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrEmpty(base64Key)) return null;

        var parts = token.Split('.');
        if (parts.Length != 2) return null;

        try
        {
            var expected = Sign(parts[0], base64Key);
            var actual = Base64UrlEncoder.DecodeBytes(parts[1]);
            if (!CryptographicOperations.FixedTimeEquals(expected, actual)) return null;

            return JsonSerializer.Deserialize<Payload>(Base64UrlEncoder.DecodeBytes(parts[0]));
        }
        catch (Exception ex) when (ex is FormatException or JsonException or ArgumentException)
        {
            return null;
        }
    }

    private static byte[] Sign(string body, string base64Key) =>
        HMACSHA256.HashData(Convert.FromBase64String(base64Key), Encoding.ASCII.GetBytes(body));
}
