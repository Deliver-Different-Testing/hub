using Hub.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using Serilog;
using Microsoft.AspNetCore.RateLimiting;

namespace Hub.Controllers;

[Route("api/[controller]")]
[EnableRateLimiting("api")]
public class LogoController(ITenantLogoService tenantLogoService) : Controller
{
    private const string FallbackLogoPath = "/images/DFRNT_HorizLogo_RGB.png";

    [HttpGet]
    public async Task<IActionResult> GetLogo()
    {
        try
        {
            var logoUrl = await tenantLogoService.GetLogoUrlAsync();

            // If it's a local path, serve the file directly
            if (logoUrl != null && logoUrl.StartsWith('/'))
            {
                return Json(new { success = true, logoUrl, isLocal = true });
            }

            // If it's an S3 URL, return the pre-signed URL
            return Json(new { success = true, logoUrl, isLocal = false });
        }
        catch (Exception)
        {
            return Json(new
                { success = false, message = "Error retrieving logo", logoUrl = "/images/DFRNT_HorizLogo_RGB.png" });
        }
    }

    /// <summary>Stable logo URL for other apps: streams the S3 logo, versioned by <paramref name="v"/> (the ETag from report-config LogoPath).</summary>
    [HttpGet("image")]
    [AllowAnonymous]
    public async Task<IActionResult> GetLogoImage([FromQuery] string? v)
    {
        try
        {
            var etag = await tenantLogoService.GetLogoETagAsync();
            if (etag is null) return Redirect(FallbackLogoPath);

            var quoted = $"\"{etag}\"";
            if (Request.Headers.IfNoneMatch.ToString().Contains(quoted, StringComparison.Ordinal))
            {
                Response.Headers.ETag = quoted;
                Response.Headers.CacheControl = CacheControlFor(v, etag);
                return StatusCode(StatusCodes.Status304NotModified);
            }

            var image = await tenantLogoService.OpenLogoImageAsync();
            if (image is null) return Redirect(FallbackLogoPath);

            Response.RegisterForDispose(image);
            // Judge immutability against the ETag of the bytes actually being sent, not the cached one.
            Response.Headers.CacheControl = CacheControlFor(v, image.ETag);
            return File(image.Content, "image/png", lastModified: null, new EntityTagHeaderValue($"\"{image.ETag}\""));
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error streaming tenant logo");
            return Redirect(FallbackLogoPath);
        }
    }

    private static string CacheControlFor(string? version, string etag) =>
        string.Equals(version, etag, StringComparison.Ordinal)
            ? "public, max-age=31536000, immutable"
            : "public, max-age=300";

    [HttpGet("exists")]
    public async Task<IActionResult> LogoExists()
    {
        try
        {
            var exists = await tenantLogoService.LogoExistsAsync();
            return Json(new { success = true, exists });
        }
        catch (Exception)
        {
            return Json(new { success = false, exists = false });
        }
    }

    [HttpPost("clear-cache")]
    public IActionResult ClearCache()
    {
        try
        {
            tenantLogoService.ClearCache();
            return Json(new { success = true, message = "Cache cleared successfully" });
        }
        catch (Exception)
        {
            return Json(new { success = false, message = "Error clearing cache" });
        }
    }
}