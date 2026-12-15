using System.Security.Cryptography;
using System.Text;

namespace EazyHost.Core.Security;

public static class ApiKeyValidator
{
    public static bool IsConfigured(string? configuredKey) =>
        !string.IsNullOrWhiteSpace(configuredKey)
        && !configuredKey.StartsWith("CHANGE-ME", StringComparison.OrdinalIgnoreCase);

    public static bool IsValid(string? providedKey, string? configuredKey)
    {
        if (!IsConfigured(configuredKey) || string.IsNullOrEmpty(providedKey))
            return false;

        var providedHash = SHA256.HashData(Encoding.UTF8.GetBytes(providedKey));
        var configuredHash = SHA256.HashData(Encoding.UTF8.GetBytes(configuredKey!));
        return CryptographicOperations.FixedTimeEquals(providedHash, configuredHash);
    }
}
