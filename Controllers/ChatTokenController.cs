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
