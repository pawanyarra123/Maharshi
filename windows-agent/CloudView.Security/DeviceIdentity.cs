using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CloudView.Security;

public sealed class HostConfiguration
{
    public string BackendHttpUrl { get; set; } = "https://cloudview.example.com";
    public string BackendWsUrl { get; set; } = "wss://cloudview.example.com";
    public string DeviceId { get; set; } = string.Empty;
    public string EncryptedDeviceSecretBase64 { get; set; } = string.Empty;
    public bool ScreenSharingEnabled { get; set; } = true;
    public bool CursorPermissionEnabled { get; set; } = true;
}

/// <summary>
/// Manages persistent device identity and DPAPI-encrypted credentials on Laptop A.
/// </summary>
public sealed class DeviceIdentity
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("CloudView.DeviceSecret.v1");
    private readonly string _configPath;

    public DeviceIdentity(string? configPath = null)
    {
        var baseDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "CloudView"
        );
        _configPath = configPath ?? Path.Combine(baseDir, "device-config.json");
    }

    public HostConfiguration? Load()
    {
        if (!File.Exists(_configPath))
        {
            return null;
        }
        var json = File.ReadAllText(_configPath, Encoding.UTF8);
        return JsonSerializer.Deserialize<HostConfiguration>(json);
    }

    public void Save(HostConfiguration config, string? plaintextDeviceSecret = null)
    {
        var dir = Path.GetDirectoryName(_configPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        if (!string.IsNullOrEmpty(plaintextDeviceSecret))
        {
            var raw = Encoding.UTF8.GetBytes(plaintextDeviceSecret);
            var protectedBytes = ProtectedData.Protect(raw, Entropy, DataProtectionScope.LocalMachine);
            config.EncryptedDeviceSecretBase64 = Convert.ToBase64String(protectedBytes);
        }

        var json = JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(_configPath, json, Encoding.UTF8);
    }

    public string UnprotectDeviceSecret(HostConfiguration config)
    {
        if (string.IsNullOrEmpty(config.EncryptedDeviceSecretBase64))
        {
            throw new InvalidOperationException("Device secret is not provisioned.");
        }
        var protectedBytes = Convert.FromBase64String(config.EncryptedDeviceSecretBase64);
        var raw = ProtectedData.Unprotect(protectedBytes, Entropy, DataProtectionScope.LocalMachine);
        return Encoding.UTF8.GetString(raw);
    }
}
