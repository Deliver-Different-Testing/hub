using Hub.Services;
using Hub.Shared;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Serilog;

namespace Hub.Features.ApiKeys;

public sealed record CustomerApiKeyRequest(int TenantId, int ContactId, string? RequestedBy);

public sealed record CustomerApiKeyResponse(
    string ApiKey, Guid ApiKeyId, DateTime GeneratedAtUtc, int HomeClientId, string? HomeClientName);

public sealed record CustomerApiKeyRefusal(string Error);

// Called by this tenant's Configurator when an admin generates a customer contact's key. Its own key
// (ConfiguratorServiceApiKey, never the partner key): the answer is a working credential.
//   200 key | 401 bad or missing key | 403 host serves another tenant | 404 no such contact
//   422 {error}: inactive | no_email | no_login | no_home_client
// requestedBy is recorded for audit only; it is never used to decide anything. The response is never cached.
[AllowAnonymous]
[EnableRateLimiting("api")]
public class CustomerApiKeyServiceController(ICustomerApiKeyService service) : Controller
{
    public const string KeyVariable = "ConfiguratorServiceApiKey";

    [HttpPost("~/api/service/customer-api-key")]
    public async Task<IActionResult> Issue(
        [FromBody] CustomerApiKeyRequest request,
        [FromHeader(Name = "X-Api-Key")] string? apiKey,
        CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        Response.Headers.Pragma = "no-cache";

        if (!ServiceApiKey.Matches(apiKey, Environment.GetEnvironmentVariable(KeyVariable)))
        {
            Log.Warning("Customer API key request rejected: invalid or missing API key");
            return Unauthorized();
        }

        if (request == null || request.TenantId <= 0 || request.ContactId <= 0) return BadRequest();

        var requestedBy = string.IsNullOrWhiteSpace(request.RequestedBy) ? "Configurator" : request.RequestedBy.Trim();
        // tblApiKey.CreatedBy is nvarchar(256): an over-long caller value must not fail the insert.
        if (requestedBy.Length > 256) requestedBy = requestedBy[..256];
        var result = await service.IssueAsync(AccountService.ExtractTenantFromHost(Request.Host.Host),
            request.TenantId, request.ContactId, requestedBy, cancellationToken);

        switch (result.Outcome)
        {
            case CustomerApiKeyOutcome.Issued:
                // Contact and key ids only; never the key.
                Log.Information(
                    "Customer API key {ApiKeyId} issued for contact {ContactId} on tenant {TenantId} by {RequestedBy}",
                    result.ApiKeyId, request.ContactId, request.TenantId, requestedBy);
                return Ok(new CustomerApiKeyResponse(result.ApiKey!, result.ApiKeyId!.Value,
                    result.GeneratedAtUtc!.Value, result.HomeClientId!.Value, result.HomeClientName));
            case CustomerApiKeyOutcome.TenantMismatch:
                return StatusCode(StatusCodes.Status403Forbidden);
            case CustomerApiKeyOutcome.ContactNotFound:
                return NotFound();
            default:
                return UnprocessableEntity(new CustomerApiKeyRefusal(result.Outcome switch
                {
                    CustomerApiKeyOutcome.Inactive => "inactive",
                    CustomerApiKeyOutcome.NoEmail => "no_email",
                    CustomerApiKeyOutcome.NoLogin => "no_login",
                    _ => "no_home_client"
                }));
        }
    }
}
