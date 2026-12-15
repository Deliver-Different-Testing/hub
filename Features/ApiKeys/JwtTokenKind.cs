namespace Hub.Features.ApiKeys;

/// <summary>
/// Explicit JWT typing (RFC 8725 s3.11) so one kind of token cannot be presented as another. Keys issued before the
/// header existed carry no typ (or "JWT") and stay valid as API keys; any other kind is refused where an API key is expected.
/// </summary>
public static class JwtTokenKind
{
    public const string ApiKey = "dfrnt-apikey+jwt";

    public static bool IsApiKey(string? typ) =>
        string.IsNullOrEmpty(typ)
        || string.Equals(typ, "JWT", StringComparison.OrdinalIgnoreCase)
        || string.Equals(typ, ApiKey, StringComparison.OrdinalIgnoreCase);
}
