using System.IO;

namespace Clipcat.Services;

public static class PairingIdentityService
{
    private static readonly string SettingsDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Clipcat");

    private static readonly string IdentityPath = Path.Combine(SettingsDir, "pairing.identity");

    public static bool TryLoadProtectedKey(out string protectedKey)
    {
        protectedKey = string.Empty;

        try
        {
            if (!File.Exists(IdentityPath))
            {
                return false;
            }

            var value = File.ReadAllText(IdentityPath).Trim();
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            protectedKey = value;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryLoadKey(out byte[] key)
    {
        key = Array.Empty<byte>();

        if (!TryLoadProtectedKey(out var protectedKey))
        {
            return false;
        }

        return SettingsService.TryReadPairingKey(protectedKey, out key, out _);
    }

    public static void SaveProtectedKey(string protectedKey)
    {
        Directory.CreateDirectory(SettingsDir);
        File.WriteAllText(IdentityPath, protectedKey);
    }

    public static void SaveKey(byte[] key)
    {
        var protectedValue = SettingsService.ProtectPairingKey(key);
        SaveProtectedKey(protectedValue);
    }
}
