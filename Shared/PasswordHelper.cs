using System.Security.Cryptography;
using Hub.Models;

namespace Hub.Shared;

public static class PasswordHelper
{
    /// <summary>
    /// call to create or check/verify a hashed password using the unique salt value
    /// </summary>
    /// <param name="password"></param>
    /// <param name="salt"></param>
    /// <returns></returns>
    /// <summary>
    /// Legacy hash kept only for verifying existing passwords during upgrade to HashPassword.
    /// Do not use for new passwords.
    /// </summary>
    public static string HashPasswordLegacy(string password, string salt)
    {
        var hashBytes = Rfc2898DeriveBytes.Pbkdf2(
            password,
            System.Text.Encoding.UTF8.GetBytes(salt + salt),
            1000,
            HashAlgorithmName.SHA1,
            64); // 64 bytes = 512 bits
        return Convert.ToHexString(hashBytes);
    }

    public const string V2Tag = "v2";
    private const string V2Algorithm = "sha256";
    private const int V2Iterations = 600_000;
    private const int V2MaxIterations = 2_000_000;
    private const int V2HashBytes = 32;

    /// <summary>
    /// Writers emit the tagged v2 format only when PasswordHashV2Writers is true. It stays off until every verifier in
    /// the estate understands the format, because a writer ahead of a verifier locks users out.
    /// </summary>
    public static bool V2WritersEnabled =>
        string.Equals(Environment.GetEnvironmentVariable("PasswordHashV2Writers"), "true", StringComparison.OrdinalIgnoreCase);

    public static bool IsTagged(string? storedHash) =>
        storedHash is not null && storedHash.StartsWith(V2Tag + "$", StringComparison.Ordinal);

    /// <summary>Self-describing <c>v2$sha256$600000$salt$hash</c> (base64 salt and hash); carries its own salt.</summary>
    public static string HashPasswordV2(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, V2Iterations, HashAlgorithmName.SHA256, V2HashBytes);
        return string.Join('$', V2Tag, V2Algorithm, V2Iterations.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Convert.ToBase64String(salt), Convert.ToBase64String(hash));
    }

    private static bool VerifyV2(string password, string stored)
    {
        var parts = stored.Split('$');
        if (parts.Length != 5 || parts[1] != V2Algorithm
            || !int.TryParse(parts[2], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var iterations)
            || iterations < 1 || iterations > V2MaxIterations)
        {
            return false;
        }

        try
        {
            var salt = Convert.FromBase64String(parts[3]);
            var expected = Convert.FromBase64String(parts[4]);
            if (salt.Length == 0 || expected.Length == 0) return false;

            var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    public static SaltHashed SaltHashNewPassword(string password)
    {
        var saltBytes = RandomNumberGenerator.GetBytes(16);
        var salted = Convert.ToBase64String(saltBytes);
        if (V2WritersEnabled)
        {
            return new SaltHashed { Salt = salted, Hashed = HashPasswordV2(password) };
        }

        var result = new SaltHashed
        {
            Salt = salted,
            Hashed = HashPassword(password, salted)
        };
        return result;
    }

    public static string HashPassword(string password, string salt)
    {
        var hashBytes = Rfc2898DeriveBytes.Pbkdf2(
            password,
            System.Text.Encoding.UTF8.GetBytes(salt + salt),
            10000,
            HashAlgorithmName.SHA256,
            64); // 64 bytes = 512 bits

        return Convert.ToHexString(hashBytes);
    }

    /// <summary>
    /// Checks a password against a stored hash, choosing the algorithm the row was written with.
    /// <para>
    /// The one place that comparison happens. It used to live privately on
    /// <c>AccountController</c>, which was fine while the portal was the only caller; Shopify
    /// merchant sign-in is a second one, and it is reachable from the public internet by proxy.
    /// </para>
    /// <para>
    /// The compare is fixed-time. The ordinal <c>==</c> it replaces returns as soon as two
    /// characters differ, which leaks how much of a guessed hash was right - and a hex hash is
    /// exactly the shape an attacker can walk one character at a time.
    /// </para>
    /// <para>
    /// A row with no credential on it - an invited user who never set a password has both columns
    /// blank and <c>IsLegacyHash = false</c> - is refused explicitly rather than left to the
    /// coincidence that hashing against an empty salt does not produce an empty string.
    /// </para>
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Obsolete", "CS0618",
        Justification = "Legacy hash needed to verify users not yet upgraded")]
    public static bool Verify(string password, string salt, string storedHash, bool isLegacy)
    {
        if (string.IsNullOrEmpty(password) || string.IsNullOrEmpty(storedHash))
        {
            return false;
        }

        if (IsTagged(storedHash))
        {
            return VerifyV2(password, storedHash);
        }

        if (string.IsNullOrEmpty(salt))
        {
            return false;
        }

        var hash = isLegacy
            ? HashPasswordLegacy(password, salt)
            : HashPassword(password, salt);

        return CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.UTF8.GetBytes(hash),
            System.Text.Encoding.UTF8.GetBytes(storedHash));
    }
}