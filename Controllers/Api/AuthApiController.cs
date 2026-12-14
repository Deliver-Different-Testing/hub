using Hub.Features.RateLimiting;
using Hub.Interfaces;
using Hub.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Hub.Controllers.Api;

[Route("api/auth")]
public class AuthApiController(IAccountService accountService, IAuthAttemptLimiter? attempts = null) : SpaApiControllerBase
{
    private string Client => HubRateLimiting.ClientKey(HttpContext);

    private IActionResult? ThrottledResetCode(string code)
    {
        return Throttled("reset-code", code, HubRateLimiting.ResetCodeTries, HubRateLimiting.ResetWindow)
            ?? Throttled("reset-code-ip", Client, HubRateLimiting.ResetCodeTriesPerAddress, HubRateLimiting.ResetWindow);
    }

    private void RecordResetCodeFailure(string code)
    {
        attempts?.Record("reset-code", code, HubRateLimiting.ResetWindow);
        attempts?.Record("reset-code-ip", Client, HubRateLimiting.ResetWindow);
    }

    private IActionResult? Throttled(string bucket, string key, int limit, TimeSpan window)
    {
        if (attempts?.RetryAfter(bucket, key, limit, window) is not { } wait) return null;

        Response.Headers.RetryAfter = Math.Max((int)Math.Ceiling(wait.TotalSeconds), 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return StatusCode(StatusCodes.Status429TooManyRequests, new ApiError("Too many attempts. Try again later."));
    }

    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> Login([FromBody] LoginViewModel model)
    {
        // A local return URL brings the user back to what they were doing, such as an AI app's
        // authorization request. Anything that could leave Hub is ignored.
        if (Throttled("login", model.Email, HubRateLimiting.LoginPerEmail, HubRateLimiting.LoginWindow) is { } throttled)
        {
            return throttled;
        }

        var localReturnUrl = !string.IsNullOrEmpty(model.ReturnUrl) && Url.IsLocalUrl(model.ReturnUrl)
            ? model.ReturnUrl
            : null;

        var result = await accountService.LoginAsync(HttpContext, model, localReturnUrl);
        if (result.Succeeded)
        {
            attempts?.Reset("login", model.Email);
            return Ok(new RedirectResponse(result.RedirectUrl));
        }

        attempts?.Record("login", model.Email, HubRateLimiting.LoginWindow);
        return BadRequest(new ApiError(result.Error!));
    }

    [HttpPost("logout")]
    [AllowAnonymous]
    public async Task<IActionResult> Logout()
    {
        await accountService.SignOutAsync(HttpContext);
        return Ok(new RedirectResponse("/Account/Login"));
    }

    [HttpPost("forgot-password")]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordViewModel model)
    {
        if (Throttled("forgot", model.Email, HubRateLimiting.ResetPerEmail, HubRateLimiting.ResetWindow) is { } throttled)
        {
            return throttled;
        }

        attempts?.Record("forgot", model.Email, HubRateLimiting.ResetWindow);
        var outcome = await accountService.ForgotPasswordAsync(model.Email, model.RecaptchaToken);

        // Every outcome but a failed captcha answers alike, so the endpoint cannot be used to
        // discover which addresses have accounts.
        return outcome == ForgotPasswordOutcome.CaptchaFailed
            ? BadRequest(new ApiError("Couldn't confirm you're not a robot. Try again."))
            : Ok(new { });
    }

    [HttpGet("reset-password/{code}")]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> ValidateResetCode(string code)
    {
        if (ThrottledResetCode(code) is { } throttled)
        {
            return throttled;
        }

        var email = await accountService.GetResetEmailAsync(code);
        if (email is null)
        {
            RecordResetCodeFailure(code);
            return NotFound(new ApiError("This reset link has expired or already been used. Request a new one."));
        }

        return Ok(new ResetCodeResponse(email));
    }

    [HttpPost("reset-password")]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordViewModel model)
    {
        if (ThrottledResetCode(model.Code) is { } throttled)
        {
            return throttled;
        }

        var result = await accountService.ResetPasswordAsync(HttpContext, model);
        if (result.Succeeded)
        {
            attempts?.Reset("reset-code", model.Code);
            return Ok(new RedirectResponse(result.RedirectUrl));
        }

        RecordResetCodeFailure(model.Code);
        return BadRequest(new ApiError(result.Error!));
    }
}
