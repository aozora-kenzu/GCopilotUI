using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using GCopilotUI.Core.Models;

namespace GCopilotUI.Core.Services;

// Mengelola file konfigurasi MCP Server di data/copilot-home/mcp-config.json dan konversi ke payload ACP session/new
public sealed class McpConfigService
{
    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    private readonly PortableStorageService _storage;
    private readonly LogService _logger;
    private readonly object _syncRoot = new();

    public McpConfigService(PortableStorageService storage, LogService logger)
    {
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public List<McpServerConfig> LoadServers()
    {
        lock (_syncRoot)
        {
            _storage.EnsureDirectories();
            if (!File.Exists(_storage.McpConfigFilePath))
            {
                return [];
            }

            try
            {
                var json = File.ReadAllText(_storage.McpConfigFilePath, Encoding.UTF8);
                using var doc = JsonDocument.Parse(json);
                var result = new List<McpServerConfig>();

                if (!doc.RootElement.TryGetProperty("mcpServers", out var serversObj) ||
                    serversObj.ValueKind != JsonValueKind.Object)
                {
                    return result;
                }

                foreach (var prop in serversObj.EnumerateObject())
                {
                    if (prop.Value.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    var item = ParseServer(prop.Name, prop.Value);
                    result.Add(item);
                }

                return result;
            }
            catch (Exception ex)
            {
                _logger.Warning("MCP", $"Failed to parse mcp-config.json: {ex.Message}");
                return [];
            }
        }
    }

    public void SaveServers(IEnumerable<McpServerConfig> servers)
    {
        ArgumentNullException.ThrowIfNull(servers);

        lock (_syncRoot)
        {
            _storage.EnsureDirectories();
            var root = new JsonObject();
            var serversNode = new JsonObject();

            foreach (var server in servers)
            {
                if (string.IsNullOrWhiteSpace(server.Name))
                {
                    continue;
                }

                var entry = new JsonObject();
                switch (server.Type)
                {
                    case McpServerType.Http:
                        entry["type"] = "http";
                        entry["url"] = server.Url.Trim();
                        if (server.Headers.Count > 0)
                        {
                            entry["headers"] = ToJsonObject(server.Headers);
                        }
                        break;

                    case McpServerType.Sse:
                        entry["type"] = "sse";
                        entry["url"] = server.Url.Trim();
                        if (server.Headers.Count > 0)
                        {
                            entry["headers"] = ToJsonObject(server.Headers);
                        }
                        break;

                    default:
                        entry["type"] = "local";
                        entry["command"] = server.Command.Trim();
                        entry["args"] = ToJsonArray(server.Args);
                        if (server.Env.Count > 0)
                        {
                            entry["env"] = ToJsonObject(server.Env);
                        }
                        break;
                }

                entry["tools"] = ToJsonArray(server.Tools.Count > 0 ? server.Tools : ["*"]);
                entry["disabled"] = !server.Enabled;

                serversNode[server.Name.Trim()] = entry;
            }

            root["mcpServers"] = serversNode;
            PortableStorageService.WriteTextAtomic(_storage.McpConfigFilePath, root.ToJsonString(WriteOptions));
            _logger.Info("MCP", $"Saved {serversNode.Count} MCP server definition(s) to data/copilot-home/mcp-config.json.");
        }
    }

    // Membangun array mcpServers standar ACP untuk dikirim pada request session/new
    public JsonArray BuildAcpMcpServersPayload(IEnumerable<McpServerConfig> servers)
    {
        var list = new JsonArray();
        foreach (var server in servers.Where(static s => s.Enabled && !string.IsNullOrWhiteSpace(s.Name)))
        {
            var obj = new JsonObject
            {
                ["name"] = server.Name.Trim()
            };

            if (server.Type == McpServerType.LocalStdio)
            {
                obj["command"] = server.Command.Trim();
                obj["args"] = ToJsonArray(server.Args);
                var envArr = new JsonArray();
                foreach (var kv in server.Env)
                {
                    envArr.Add(new JsonObject { ["name"] = kv.Key, ["value"] = kv.Value });
                }
                obj["env"] = envArr;
            }
            else
            {
                obj["type"] = server.Type == McpServerType.Sse ? "sse" : "http";
                obj["url"] = server.Url.Trim();
                var headerArr = new JsonArray();
                foreach (var kv in server.Headers)
                {
                    headerArr.Add(new JsonObject { ["name"] = kv.Key, ["value"] = kv.Value });
                }
                obj["headers"] = headerArr;
            }

            list.Add(obj);
        }

        return list;
    }

    private static McpServerConfig ParseServer(string name, JsonElement el)
    {
        var typeRaw = el.TryGetProperty("type", out var tEl) ? tEl.GetString() : null;
        var hasUrl = el.TryGetProperty("url", out var urlEl) && !string.IsNullOrWhiteSpace(urlEl.GetString());

        var type = typeRaw?.ToLowerInvariant() switch
        {
            "http" => McpServerType.Http,
            "sse" => McpServerType.Sse,
            _ => hasUrl ? McpServerType.Http : McpServerType.LocalStdio
        };

        var disabled = el.TryGetProperty("disabled", out var disEl) && disEl.ValueKind == JsonValueKind.True;

        var cfg = new McpServerConfig
        {
            Name = name,
            Type = type,
            Enabled = !disabled,
            Command = el.TryGetProperty("command", out var cmdEl) ? cmdEl.GetString() ?? string.Empty : string.Empty,
            Url = hasUrl ? urlEl.GetString() ?? string.Empty : string.Empty,
            Args = ReadStringList(el, "args"),
            Tools = ReadStringList(el, "tools"),
            Env = ReadStringDictionary(el, "env"),
            Headers = ReadStringDictionary(el, "headers")
        };

        if (cfg.Tools.Count == 0)
        {
            cfg.Tools.Add("*");
        }

        return cfg;
    }

    private static List<string> ReadStringList(JsonElement obj, string propertyName)
    {
        var list = new List<string>();
        if (!obj.TryGetProperty(propertyName, out var arr) || arr.ValueKind != JsonValueKind.Array)
        {
            return list;
        }

        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
            {
                var value = item.GetString();
                if (!string.IsNullOrWhiteSpace(value))
                {
                    list.Add(value);
                }
            }
        }

        return list;
    }

    private static Dictionary<string, string> ReadStringDictionary(JsonElement obj, string propertyName)
    {
        var dict = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!obj.TryGetProperty(propertyName, out var map) || map.ValueKind != JsonValueKind.Object)
        {
            return dict;
        }

        foreach (var prop in map.EnumerateObject())
        {
            if (prop.Value.ValueKind == JsonValueKind.String)
            {
                dict[prop.Name] = prop.Value.GetString() ?? string.Empty;
            }
        }

        return dict;
    }

    private static JsonArray ToJsonArray(IEnumerable<string> values)
    {
        var arr = new JsonArray();
        foreach (var v in values)
        {
            arr.Add(v);
        }

        return arr;
    }

    private static JsonObject ToJsonObject(IDictionary<string, string> map)
    {
        var obj = new JsonObject();
        foreach (var kv in map)
        {
            obj[kv.Key] = kv.Value;
        }

        return obj;
    }
}
