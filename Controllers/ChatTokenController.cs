using Hub.Controllers.Api;
using Hub.Features.ChatToken;
using Hub.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Hub.Controllers;

/// <summary>
/// Hands a signed-in user a short-lived token for the DFRNT live chat host. The POST needs the antiforgery header, so another site
/// can't mint one with the user's cookie. The widget asks again for each connection rather than holding a long-lived token.
/// </summary>
[Route("api/chat")]
[Authorize]
public sealed class ChatTokenController(ChatTokenMinter minter, ChatTokenOptions options) : SpaApiControllerBase
{
    /// <summary>Whether the live chat widget should show, and where the chat host is.</summary>
    [HttpGet("status")]
    public IActionResult Status() =>
        Ok(options.Enabled && Uri.TryCreate(options.ChatUrl, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps
            ? new { enabled = true, url = url.GetLeftPart(UriPartial.Authority) }
            : new { enabled = false, url = (string?)null });

    [HttpPost("token")]
    public IActionResult Token()
    {
        if (!options.Enabled)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "no-store";
        return minter.Mint(User) is { } result
            ? Ok(new { token = result.Token, expiresAtUtc = result.ExpiresAtUtc })
            : StatusCode(StatusCodes.Status503ServiceUnavailable, new ApiError("Live chat isn't available right now. Try again later."));
    }
}
