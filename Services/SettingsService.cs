using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using Clipcat.Models;

namespace Clipcat.Services;

public static class SettingsService
{
    private const string ProtectedKeyPrefix = "dpapi:";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private static readonly string SettingsDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Clipcat");

    private static readonly string SettingsPath = Path.Combine(SettingsDir, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsPath))
            {
                return new AppSettings();
            }

            var json = File.ReadAllText(SettingsPath);
            return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
        }
        catch
        {
            return new AppSettings();
        }
    }

    public static void Save(AppSettings settings)
    {
        Directory.CreateDirectory(SettingsDir);
        var json = JsonSerializer.Serialize(settings, JsonOptions);
        File.WriteAllText(SettingsPath, json);
    }

    public static bool TryReadPairingKey(string? storedValue, out byte[] key, out bool needsMigration)
    {
        key = Array.Empty<byte>();
        needsMigration = false;

        if (string.IsNullOrWhiteSpace(storedValue))
        {
            return false;
        }

        if (storedValue.StartsWith(ProtectedKeyPrefix, StringComparison.Ordinal))
        {
            try
            {
                var protectedBytes = Convert.FromBase64String(storedValue[ProtectedKeyPrefix.Length..]);
                var unprotected = ProtectedData.Unprotect(protectedBytes, optionalEntropy: null, DataProtectionScope.CurrentUser);
                if (unprotected.Length != AesGcmCrypto.KeySizeBytes)
                {
                    return false;
                }

                key = unprotected;
                return true;
            }
            catch
            {
                return false;
            }
        }

        try
        {
            var decoded = Convert.FromBase64String(storedValue);
            if (decoded.Length != AesGcmCrypto.KeySizeBytes)
            {
                return false;
            }

            key = decoded;
            needsMigration = true;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static string ProtectPairingKey(byte[] key)
    {
        var protectedBytes = ProtectedData.Protect(key, optionalEntropy: null, DataProtectionScope.CurrentUser);
        return ProtectedKeyPrefix + Convert.ToBase64String(protectedBytes);
    }
}
