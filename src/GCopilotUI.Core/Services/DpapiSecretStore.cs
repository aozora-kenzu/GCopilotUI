using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GCopilotUI.Core.Services.Abstractions;

namespace GCopilotUI.Core.Services;

// Penyimpanan rahasia lokal menggunakan Windows DPAPI (CurrentUser scope) di data/secrets.dat
public sealed class DpapiSecretStore : ISecretStore
{
    public const string GitHubPatKey = "github_pat";
    public const string ByokApiKey = "byok_api_key";

    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("GCopilotUI::AKZTeam::DPAPI::v1");
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly PortableStorageService _storage;
    private readonly object _syncRoot = new();

    public DpapiSecretStore(PortableStorageService storage)
    {
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        RegisterExistingSecrets();
    }

    public string? GetSecret(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        lock (_syncRoot)
        {
            var map = ReadEncryptedMapLenient();
            if (!map.TryGetValue(key, out var protectedBase64) || string.IsNullOrWhiteSpace(protectedBase64))
            {
                return null;
            }

            byte[]? rawBytes = null;
            try
            {
                var protectedBytes = Convert.FromBase64String(protectedBase64);
                rawBytes = ProtectedData.Unprotect(protectedBytes, Entropy, DataProtectionScope.CurrentUser);
                var plainText = Encoding.UTF8.GetString(rawBytes);
                SecretMasker.RegisterSecret(plainText);
                return plainText;
            }
            catch
            {
                return null;
            }
            finally
            {
                if (rawBytes is not null)
                {
                    CryptographicOperations.ZeroMemory(rawBytes);
                }
            }
        }
    }

    public void SetSecret(string key, string value)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new ArgumentException("Secret key cannot be empty.", nameof(key));
        }

        if (string.IsNullOrWhiteSpace(value))
        {
            RemoveSecret(key);
            return;
        }

        var trimmed = value.Trim();

        lock (_syncRoot)
        {
            var map = ReadEncryptedMapStrict();
            var rawBytes = Encoding.UTF8.GetBytes(trimmed);
            try
            {
                var protectedBytes = ProtectedData.Protect(rawBytes, Entropy, DataProtectionScope.CurrentUser);
                map[key] = Convert.ToBase64String(protectedBytes);
                WriteEncryptedMap(map);
                SecretMasker.RegisterSecret(trimmed);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(rawBytes);
            }
        }
    }

    public void RemoveSecret(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return;
        }

        lock (_syncRoot)
        {
            var existing = GetSecret(key);
            var map = ReadEncryptedMapStrict();
            if (map.Remove(key))
            {
                WriteEncryptedMap(map);
            }

            SecretMasker.UnregisterSecret(existing);
        }
    }

    public bool HasSecret(string key) => !string.IsNullOrWhiteSpace(GetSecret(key));

    private void RegisterExistingSecrets()
    {
        try
        {
            var map = ReadEncryptedMapLenient();
            foreach (var key in map.Keys.ToList())
            {
                _ = GetSecret(key);
            }
        }
        catch
        {
            // Abaikan error dekripsi saat startup jika file dipindah dari akun Windows lain
        }
    }

    // Untuk pembacaan: kegagalan baca dianggap "tidak ada secret"
    private Dictionary<string, string> ReadEncryptedMapLenient()
    {
        try
        {
            return ReadEncryptedMapStrict();
        }
        catch
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }

    // Untuk penulisan: gagal baca/parse WAJIB melempar exception agar secret lain tidak tertimpa map kosong
    private Dictionary<string, string> ReadEncryptedMapStrict()
    {
        _storage.EnsureDirectories();
        if (!File.Exists(_storage.SecretsFilePath))
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        const int maxAttempts = 4;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var json = File.ReadAllText(_storage.SecretsFilePath, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(json))
                {
                    return new Dictionary<string, string>(StringComparer.Ordinal);
                }

                var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(json, JsonOptions);
                return parsed is null
                    ? new Dictionary<string, string>(StringComparer.Ordinal)
                    : new Dictionary<string, string>(parsed, StringComparer.Ordinal);
            }
            catch (IOException) when (attempt < maxAttempts)
            {
                Thread.Sleep(50 * attempt);
            }
            catch (JsonException ex)
            {
                throw new InvalidOperationException("secrets.dat is unreadable or corrupted; refusing to overwrite it.", ex);
            }
        }
    }

    private void WriteEncryptedMap(Dictionary<string, string> map)
    {
        _storage.EnsureDirectories();
        var json = JsonSerializer.Serialize(map, JsonOptions);
        PortableStorageService.WriteTextAtomic(_storage.SecretsFilePath, json);
    }
}
