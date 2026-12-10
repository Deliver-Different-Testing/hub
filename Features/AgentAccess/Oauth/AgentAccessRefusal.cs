using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using OpenIddict.Server.AspNetCore;

namespace Hub.Features.AgentAccess.Oauth;

internal static class AgentAccessRefusal
{
    // An OpenIddict error response: the server middleware turns the Forbid into the OAuth error body.
    public static IActionResult Refuse(this ControllerBase controller, string error, string? description) =>
        controller.Forbid(
            new AuthenticationProperties(new Dictionary<string, string?>
            {
                [OpenIddictServerAspNetCoreConstants.Properties.Error] = error,
                [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = description
            }),
            OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
}
