using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using GCopilotUI.Core.Models;

namespace GCopilotUI.Core.Services;

// Mengelola seluruh jalur penyimpanan portable di folder data/ di sebelah executable (zero %AppData%, zero Registry)
public sealed class PortableStorageService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly object _syncRoot = new();

    public PortableStorageService(string? baseDirectory = null)
    {
        BaseDirectory = string.IsNullOrWhiteSpace(baseDirectory)
            ? AppContext.BaseDirectory
            : Path.GetFullPath(baseDirectory);

        DataDirectory = Path.Combine(BaseDirectory, "data");
        BinDirectory = Path.Combine(DataDirectory, "bin");
        CopilotHomeDirectory = Path.Combine(DataDirectory, "copilot-home");
        SessionsDirectory = Path.Combine(DataDirectory, "sessions");
        LogsDirectory = Path.Combine(DataDirectory, "logs");
        PastedImagesDirectory = Path.Combine(DataDirectory, "pasted-images");

        SettingsFilePath = Path.Combine(DataDirectory, "settings.json");
        SecretsFilePath = Path.Combine(DataDirectory, "secrets.dat");
        WindowStateFilePath = Path.Combine(DataDirectory, "window-state.json");
        McpConfigFilePath = Path.Combine(CopilotHomeDirectory, "mcp-config.json");
        PortableCopilotExecutablePath = Path.Combine(BinDirectory, "copilot.exe");
    }

    public string BaseDirectory { get; }
    public string DataDirectory { get; }
    public string BinDirectory { get; }
    public string CopilotHomeDirectory { get; }
    public string SessionsDirectory { get; }
    public string LogsDirectory { get; }
    public string PastedImagesDirectory { get; }
    public string SettingsFilePath { get; }
    public string SecretsFilePath { get; }
    public string WindowStateFilePath { get; }
    public string McpConfigFilePath { get; }
    public string PortableCopilotExecutablePath { get; }

    public void EnsureDirectories()
    {
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(BinDirectory);
        Directory.CreateDirectory(CopilotHomeDirectory);
        Directory.CreateDirectory(SessionsDirectory);
        Directory.CreateDirectory(LogsDirectory);
    }

    public AppSettings LoadSettings()
    {
        lock (_syncRoot)
        {
            EnsureDirectories();
            if (!File.Exists(SettingsFilePath))
            {
                return new AppSettings();
            }

            try
            {
                var json = File.ReadAllText(SettingsFilePath, Encoding.UTF8);
                var parsed = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (parsed is not null)
                {
                    AnimationPolicyHelper.Normalize(parsed);
                    return parsed;
                }

                return new AppSettings();
            }
            catch
            {
                // Fallback aman ke default jika file JSON rusak
                return new AppSettings();
            }
        }
    }

    public void SaveSettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        lock (_syncRoot)
        {
            EnsureDirectories();
            var json = JsonSerializer.Serialize(settings, JsonOptions);
            WriteTextAtomic(SettingsFilePath, json);
        }
    }

    public WindowStateData LoadWindowState()
    {
        lock (_syncRoot)
        {
            EnsureDirectories();
            if (!File.Exists(WindowStateFilePath))
            {
                return new WindowStateData();
            }

            try
            {
                var json = File.ReadAllText(WindowStateFilePath, Encoding.UTF8);
                return JsonSerializer.Deserialize<WindowStateData>(json, JsonOptions) ?? new WindowStateData();
            }
            catch
            {
                return new WindowStateData();
            }
        }
    }

    public void SaveWindowState(WindowStateData state)
    {
        ArgumentNullException.ThrowIfNull(state);

        lock (_syncRoot)
        {
            EnsureDirectories();
            var json = JsonSerializer.Serialize(state, JsonOptions);
            WriteTextAtomic(WindowStateFilePath, json);
        }
    }

    public static void WriteTextAtomic(string targetPath, string content)
    {
        var directory = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tempPath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(tempPath, targetPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch
                {
                    // Abaikan kegagalan pembersihan file sementara
                }
            }
        }
    }
}
