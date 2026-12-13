using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Hub.Features.AgentAccess.Keys;
using Hub.Interfaces;
using Hub.Models;
using Hub.Shared;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace Hub.Features.ApiKeys;

// The one place a customer API key is made, for both the Hub Settings button and Configurator's service endpoint,
// so the two produce identical tokens (spec JACOB-CUSTOMER-API-KEY-2026-12-03 s4.3).
//
// The key is an HS256 JWT. Its jti is the id of a tblApiKey row in the tenant DB; api accepts the key only while that
// row exists and is not revoked. Issuing a key revokes every older key the contact holds, in the same transaction.
// A key made before this existed has no jti and no row: it keeps working until the contact gets a row.
public sealed class ApiKeyIssuer(
    DynamicDespatchDbContext context,
    IDespatchRepository despatchRepository,
    AgentAccessKeyHolder? signingKeys = null) : IApiKeyIssuer
{
    public async Task<IssuedApiKey> IssueAsync(ApiKeySubject subject, string createdBy, string createdVia,
        CancellationToken cancellationToken = default)
    {
        var subAccounts = await despatchRepository.FetchSubAccountsAsync(subject.ClientId);
        var apiKeyId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        var createdAtUtc = new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);

        var token = new JwtSecurityTokenHandler().WriteToken(CreateToken(subject, subAccounts, apiKeyId));

        // Serializable: two concurrent issues for one contact must not both revoke-then-insert and leave two live keys.
        // The price is that one of two racing issues is chosen as a deadlock victim (1205): it is rerun, not failed.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await TryIssueAsync(subject, createdBy, createdVia, apiKeyId, createdAtUtc, cancellationToken);
                break;
            }
            catch (Exception ex) when (attempt < MaxAttempts && IsDeadlock(ex))
            {
                context.ChangeTracker.Clear();
            }
        }

        return new IssuedApiKey(token, apiKeyId, createdAtUtc);
    }

    private const int DeadlockVictim = 1205;
    private const int MaxAttempts = 3;

    private static bool IsDeadlock(Exception ex) =>
        ex is SqlException { Number: DeadlockVictim } || ex.InnerException is SqlException { Number: DeadlockVictim };

    private async Task TryIssueAsync(ApiKeySubject subject, string createdBy, string createdVia, Guid apiKeyId,
        DateTime createdAtUtc, CancellationToken cancellationToken)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken);
        await context.TblApiKeys
            .Where(k => k.ContactId == subject.ContactId && k.RevokedAtUtc == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(k => k.RevokedAtUtc, createdAtUtc)
                .SetProperty(k => k.RevokedBy, createdBy), cancellationToken);

        context.TblApiKeys.Add(new TblApiKey
        {
            ApiKeyId = apiKeyId,
            ContactId = subject.ContactId,
            ClientId = subject.ClientId,
            CreatedAtUtc = createdAtUtc,
            CreatedBy = createdBy,
            CreatedVia = createdVia
        });
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private JwtSecurityToken CreateToken(ApiKeySubject subject, string subAccounts, Guid apiKeyId)
    {
        var signingKey = new SymmetricSecurityKey(
            Encoding.UTF8.GetBytes(Environment.GetEnvironmentVariable("JWTSecretKey") ?? string.Empty));

        var sensitiveClaims = ApiKeySigning.OmitConnection
            ? JsonSerializer.Serialize(new
            {
                ClientId = subject.ClientId.ToString(),
                SubAccounts = subAccounts,
                ContactId = subject.ContactId.ToString(),
                TenantId = subject.TenantId.ToString(),
                TimeZone = subject.TimeZone,
                subject.TenantCode
            })
            : JsonSerializer.Serialize(new
            {
                ClientId = subject.ClientId.ToString(),
                SubAccounts = subAccounts,
                ContactId = subject.ContactId.ToString(),
                TenantId = subject.TenantId.ToString(),
                subject.Connection,
                TimeZone = subject.TimeZone,
                subject.TenantCode
            });
        var encryptedClaims = ClaimsCipher.Encrypt(sensitiveClaims,
            Environment.GetEnvironmentVariable("ClaimsKey") ?? string.Empty);

        var claims = new[]
        {
            new Claim(ClaimTypes.Name, subject.Email),
            new Claim("SC", encryptedClaims),
            new Claim(JwtRegisteredClaimNames.Jti, apiKeyId.ToString())
        };

        var audience = Environment.GetEnvironmentVariable("ApiKeyAudience") is { Length: > 0 } apiKeyAudience
            ? apiKeyAudience
            : Environment.GetEnvironmentVariable("Audience");

        var token = new JwtSecurityToken(
            issuer: Environment.GetEnvironmentVariable("Issuer"),
            audience: audience,
            claims: claims,
            expires: DateTime.UtcNow.AddDays(7), // api never checks the lifetime; revocation is the jti row
            signingCredentials: ApiKeySigning.SigningKey(signingKeys) is { } rsa
                ? new SigningCredentials(rsa, SecurityAlgorithms.RsaSha256)
                : new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256));
        token.Header["typ"] = JwtTokenKind.ApiKey;
        return token;
    }
}
