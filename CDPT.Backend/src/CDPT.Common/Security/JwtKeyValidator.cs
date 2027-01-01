using System.Text;

namespace CDPT.Common.Security;

public static class JwtKeyValidator
{
    public static string RequireSigningKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key) || Encoding.UTF8.GetByteCount(key) < 32)
        {
            throw new InvalidOperationException(
                "Auth:JwtKey is missing or shorter than 32 UTF-8 bytes. " +
                "Configure Auth:JwtKey in the local appsettings.json or appsettings.Local.json.");
        }

        return key;
    }
}
