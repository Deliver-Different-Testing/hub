using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Hub.Shared;

public static class TenantApiKey
{
    public const string HeaderName = "X-Tenant-Key";

    public static string Derive(string master, int tenantId)
    {
        var data = Encoding.UTF8.GetBytes("dfrnt-tenants-api|v1|" + tenantId.ToString(CultureInfo.InvariantCulture));
        var mac = HMACSHA256.HashData(Encoding.UTF8.GetBytes(master), data);
        return Convert.ToBase64String(mac).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public static bool Matches(string? presented, string? master, int tenantId) =>
        !string.IsNullOrEmpty(master) && ServiceApiKey.Matches(presented, Derive(master, tenantId));
}
