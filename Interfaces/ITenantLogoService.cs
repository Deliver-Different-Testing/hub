namespace Hub.Interfaces;

public interface ITenantLogoService
{
    Task<string?> GetLogoUrlAsync();
    Task<bool> LogoExistsAsync();

    /// <summary>The S3 ETag of the tenant logo without quotes; null when there is no logo or bucket.</summary>
    Task<string?> GetLogoETagAsync();

    /// <summary>Opens the logo object for streaming; null when there is no logo or bucket. The caller disposes it.</summary>
    Task<TenantLogoImage?> OpenLogoImageAsync();

    void ClearCache();
}

public sealed class TenantLogoImage(Stream content, string eTag, IDisposable? owner) : IDisposable
{
    public Stream Content { get; } = content;

    /// <summary>The ETag without quotes.</summary>
    public string ETag { get; } = eTag;

    public void Dispose()
    {
        Content.Dispose();
        owner?.Dispose();
    }
}
