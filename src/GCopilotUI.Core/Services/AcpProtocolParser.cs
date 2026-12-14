using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using GCopilotUI.Core.Models.Acp;

namespace GCopilotUI.Core.Services;

// Parser NDJSON JSON-RPC 2.0 dan payload ACP yang toleran terhadap variasi format server Copilot CLI
public static class AcpProtocolParser
{
    public static bool TryParseRpcLine(string? line, out AcpRpcMessage? message)
    {
        message = null;
        if (string.IsNullOrWhiteSpace(line))
        {
            return false;
        }

        var trimmed = line.Trim();
        if (!trimmed.StartsWith('{'))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            var hasMethod = root.TryGetProperty("method", out var methodEl) &&
                            methodEl.ValueKind == JsonValueKind.String &&
                            !string.IsNullOrWhiteSpace(methodEl.GetString());
            var method = hasMethod ? methodEl.GetString()! : string.Empty;

            var hasId = root.TryGetProperty("id", out var idEl) &&
                        idEl.ValueKind is JsonValueKind.Number or JsonValueKind.String;

            JsonElement? rawId = hasId ? idEl.Clone() : null;
            string? idKey = hasId ? NormalizeIdKey(idEl) : null;

            JsonElement? paramsEl = root.TryGetProperty("params", out var pEl) ? pEl.Clone() : null;
            JsonElement? resultEl = root.TryGetProperty("result", out var rEl) ? rEl.Clone() : null;

            AcpRpcError? error = null;
            if (root.TryGetProperty("error", out var errEl) && errEl.ValueKind == JsonValueKind.Object)
            {
                error = new AcpRpcError
                {
                    Code = errEl.TryGetProperty("code", out var cEl) && cEl.TryGetInt32(out var codeVal) ? codeVal : -1,
                    Message = errEl.TryGetProperty("message", out var mEl) ? mEl.GetString() ?? "Unknown RPC error" : "Unknown RPC error",
                    Data = errEl.TryGetProperty("data", out var dEl) ? dEl.GetRawText() : null
                };
            }

            var kind = hasMethod
                ? (hasId ? AcpRpcMessageKind.InboundRequest : AcpRpcMessageKind.Notification)
                : (hasId ? AcpRpcMessageKind.Response : AcpRpcMessageKind.Unknown);

            message = new AcpRpcMessage
            {
                Kind = kind,
                IdKey = idKey,
                RawId = rawId,
                Method = method,
                Params = paramsEl,
                Result = resultEl,
                Error = error
            };

            return kind != AcpRpcMessageKind.Unknown;
        }
        catch
        {
            return false;
        }
    }

    public static AcpSessionUpdate? ParseSessionUpdate(JsonElement paramsElement)
    {
        if (paramsElement.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var sessionId = ReadString(paramsElement, "sessionId");
        var updateEl = paramsElement.TryGetProperty("update", out var uEl) && uEl.ValueKind == JsonValueKind.Object
            ? uEl
            : paramsElement;

        var rawType = ReadString(updateEl, "sessionUpdate");
        if (string.IsNullOrWhiteSpace(rawType))
        {
            rawType = ReadString(updateEl, "type");
        }

        var update = new AcpSessionUpdate
        {
            SessionId = sessionId,
            RawUpdateType = rawType
        };

        switch (rawType.ToLowerInvariant())
        {
            case "agent_message_chunk":
            case "message_chunk":
                update.Kind = AcpSessionUpdateKind.AgentMessageChunk;
                update.TextDelta = ExtractContentText(updateEl);
                return update;

            case "agent_thought_chunk":
            case "thought_chunk":
                update.Kind = AcpSessionUpdateKind.AgentThoughtChunk;
                update.TextDelta = ExtractContentText(updateEl);
                return update;

            case "tool_call":
                update.Kind = AcpSessionUpdateKind.ToolCall;
                update.ToolCall = ParseToolCall(updateEl);
                return update;

            case "tool_call_update":
                update.Kind = AcpSessionUpdateKind.ToolCallUpdate;
                update.ToolCall = ParseToolCall(updateEl);
                return update;

            case "plan":
                update.Kind = AcpSessionUpdateKind.Plan;
                update.PlanEntries = ParsePlanEntries(updateEl);
                return update;

            case "available_commands_update":
                update.Kind = AcpSessionUpdateKind.AvailableCommandsUpdate;
                update.AvailableCommands = ParseAvailableCommands(updateEl);
                return update;

            case "current_mode_update":
                update.Kind = AcpSessionUpdateKind.ModeUpdate;
                update.CurrentModeId = ReadString(updateEl, "currentModeId");
                return update;

            default:
                update.Kind = AcpSessionUpdateKind.Unknown;
                return update;
        }
    }

    public static AcpPermissionRequest? ParsePermissionRequest(
        string requestIdKey,
        JsonElement? rawRequestId,
        JsonElement paramsElement)
    {
        if (paramsElement.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var sessionId = ReadString(paramsElement, "sessionId");
        var toolCall = paramsElement.TryGetProperty("toolCall", out var tcEl) && tcEl.ValueKind == JsonValueKind.Object
            ? ParseToolCall(tcEl)
            : new AcpToolCallInfo { Title = ReadString(paramsElement, "title") };

        var options = new List<AcpPermissionOption>();
        if (paramsElement.TryGetProperty("options", out var optsEl) && optsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var opt in optsEl.EnumerateArray())
            {
                if (opt.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var optId = ReadString(opt, "optionId");
                if (string.IsNullOrWhiteSpace(optId))
                {
                    optId = ReadString(opt, "id");
                }

                var name = ReadString(opt, "name");
                var kind = ReadString(opt, "kind");

                if (!string.IsNullOrWhiteSpace(optId))
                {
                    options.Add(new AcpPermissionOption
                    {
                        OptionId = optId,
                        Name = string.IsNullOrWhiteSpace(name) ? optId : name,
                        Kind = kind
                    });
                }
            }
        }

        return new AcpPermissionRequest
        {
            RequestIdKey = requestIdKey,
            RawRequestId = rawRequestId,
            SessionId = sessionId,
            ToolCall = toolCall,
            Options = options,
            RequestedAt = DateTimeOffset.UtcNow
        };
    }

    public static string? ResolveOptionIdForDecision(
        AcpPermissionRequest request,
        AcpPermissionDecision decision)
    {
        if (decision.Kind == AcpPermissionDecisionKind.Cancel)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(decision.SelectedOptionId))
        {
            return decision.SelectedOptionId;
        }

        var options = request.Options;
        if (options.Count == 0)
        {
            return null;
        }

        return decision.Kind switch
        {
            AcpPermissionDecisionKind.AllowOnce =>
                FindOptionByKind(options, "allow_once") ??
                options.FirstOrDefault(static o =>
                    o.Kind.StartsWith("allow", StringComparison.OrdinalIgnoreCase) &&
                    !o.Kind.Contains("always", StringComparison.OrdinalIgnoreCase))?.OptionId,

            AcpPermissionDecisionKind.AllowSession =>
                FindOptionByKind(options, "allow_always") ??
                FindOptionByKind(options, "allow_once") ??
                options.FirstOrDefault(static o => o.Kind.StartsWith("allow", StringComparison.OrdinalIgnoreCase))?.OptionId,

            AcpPermissionDecisionKind.Deny =>
                FindOptionByKind(options, "reject_once") ??
                FindOptionByKind(options, "reject_always") ??
                options.FirstOrDefault(static o =>
                    o.Kind.StartsWith("reject", StringComparison.OrdinalIgnoreCase) ||
                    o.Kind.StartsWith("deny", StringComparison.OrdinalIgnoreCase))?.OptionId,

            _ => null
        };
    }

    public static string BuildPermissionResponseJson(
        JsonElement rawRequestId,
        AcpPermissionRequest request,
        AcpPermissionDecision decision)
    {
        var optionId = ResolveOptionIdForDecision(request, decision);
        var outcomeObj = string.IsNullOrWhiteSpace(optionId)
            ? new JsonObject { ["outcome"] = "cancelled" }
            : new JsonObject
            {
                ["outcome"] = "selected",
                ["optionId"] = optionId
            };

        var responseObj = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = JsonNode.Parse(rawRequestId.GetRawText()),
            ["result"] = new JsonObject
            {
                ["outcome"] = outcomeObj
            }
        };

        return responseObj.ToJsonString();
    }

    public static string BuildMethodNotFoundResponseJson(JsonElement rawRequestId, string method)
    {
        var responseObj = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = JsonNode.Parse(rawRequestId.GetRawText()),
            ["error"] = new JsonObject
            {
                ["code"] = -32601,
                ["message"] = $"Client method not supported: {method}"
            }
        };

        return responseObj.ToJsonString();
    }

    internal static string NormalizeIdKey(JsonElement idEl) =>
        idEl.ValueKind switch
        {
            JsonValueKind.String => idEl.GetString() ?? string.Empty,
            JsonValueKind.Number => idEl.GetRawText(),
            _ => idEl.GetRawText()
        };

    private static string? FindOptionByKind(IEnumerable<AcpPermissionOption> options, string expectedKind) =>
        options.FirstOrDefault(o => string.Equals(o.Kind, expectedKind, StringComparison.OrdinalIgnoreCase))?.OptionId;

    private static AcpToolCallInfo ParseToolCall(JsonElement el)
    {
        var info = new AcpToolCallInfo
        {
            ToolCallId = ReadString(el, "toolCallId"),
            Title = ReadString(el, "title"),
            Kind = ReadString(el, "kind"),
            Status = ReadString(el, "status")
        };

        if (string.IsNullOrWhiteSpace(info.ToolCallId))
        {
            info.ToolCallId = ReadString(el, "id");
        }

        if (string.IsNullOrWhiteSpace(info.Title))
        {
            info.Title = ReadString(el, "name");
        }

        if (string.IsNullOrWhiteSpace(info.Status))
        {
            info.Status = "in_progress";
        }

        if (el.TryGetProperty("rawInput", out var rawIn))
        {
            info.InputSummary = ToolDetailsFormatter.FormatInputElement(rawIn, 1600);
        }
        else if (el.TryGetProperty("input", out var inputEl))
        {
            info.InputSummary = ToolDetailsFormatter.FormatInputElement(inputEl, 1600);
        }

        if (el.TryGetProperty("rawOutput", out var rawOut))
        {
            info.OutputSummary = ToolDetailsFormatter.FormatOutputElement(rawOut, 2800);
        }
        else if (el.TryGetProperty("content", out var contentEl))
        {
            info.OutputSummary = ToolDetailsFormatter.FormatRawFallback(ExtractTextFromContentElement(contentEl), isOutput: true, 2800);
        }

        if (el.TryGetProperty("locations", out var locsEl) && locsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var loc in locsEl.EnumerateArray())
            {
                if (loc.ValueKind == JsonValueKind.Object)
                {
                    var path = ReadString(loc, "path");
                    if (!string.IsNullOrWhiteSpace(path))
                    {
                        var lineSuffix = loc.TryGetProperty("line", out var lEl) && lEl.TryGetInt32(out var lineNo)
                            ? $":{lineNo}"
                            : string.Empty;
                        info.Locations.Add(path + lineSuffix);
                    }
                }
                else if (loc.ValueKind == JsonValueKind.String)
                {
                    var path = loc.GetString();
                    if (!string.IsNullOrWhiteSpace(path))
                    {
                        info.Locations.Add(path);
                    }
                }
            }
        }

        return info;
    }

    private static List<AcpPlanEntry> ParsePlanEntries(JsonElement el)
    {
        var entries = new List<AcpPlanEntry>();
        if (!el.TryGetProperty("entries", out var arr) || arr.ValueKind != JsonValueKind.Array)
        {
            return entries;
        }

        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            entries.Add(new AcpPlanEntry
            {
                Content = ReadString(item, "content"),
                Priority = ReadString(item, "priority"),
                Status = ReadString(item, "status")
            });
        }

        return entries;
    }

    private static List<AcpCommandInfo> ParseAvailableCommands(JsonElement el)
    {
        var commands = new List<AcpCommandInfo>();
        if (!el.TryGetProperty("availableCommands", out var arr) || arr.ValueKind != JsonValueKind.Array)
        {
            return commands;
        }

        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var name = ReadString(item, "name").TrimStart('/');
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            var hint = string.Empty;
            if (item.TryGetProperty("input", out var inputEl) && inputEl.ValueKind == JsonValueKind.Object)
            {
                hint = ReadString(inputEl, "hint");
            }

            commands.Add(new AcpCommandInfo
            {
                Name = name,
                Description = ReadString(item, "description"),
                InputHint = hint
            });
        }

        return commands;
    }

    private static string ExtractContentText(JsonElement updateEl)
    {
        if (updateEl.TryGetProperty("content", out var contentEl))
        {
            return ExtractTextFromContentElement(contentEl);
        }

        if (updateEl.TryGetProperty("text", out var textEl) && textEl.ValueKind == JsonValueKind.String)
        {
            return textEl.GetString() ?? string.Empty;
        }

        return string.Empty;
    }

    private static string ExtractTextFromContentElement(JsonElement contentEl)
    {
        switch (contentEl.ValueKind)
        {
            case JsonValueKind.String:
                return contentEl.GetString() ?? string.Empty;

            case JsonValueKind.Object:
                if (contentEl.TryGetProperty("text", out var tEl) && tEl.ValueKind == JsonValueKind.String)
                {
                    return tEl.GetString() ?? string.Empty;
                }
                if (contentEl.TryGetProperty("content", out var nestedEl))
                {
                    return ExtractTextFromContentElement(nestedEl);
                }
                if (contentEl.TryGetProperty("newText", out var diffNewEl) && diffNewEl.ValueKind == JsonValueKind.String)
                {
                    var path = ReadString(contentEl, "path");
                    return string.IsNullOrWhiteSpace(path)
                        ? diffNewEl.GetString() ?? string.Empty
                        : $"Diff: {path}";
                }
                return string.Empty;

            case JsonValueKind.Array:
                var sb = new StringBuilder();
                foreach (var block in contentEl.EnumerateArray())
                {
                    var part = ExtractTextFromContentElement(block);
                    if (!string.IsNullOrEmpty(part))
                    {
                        if (sb.Length > 0)
                        {
                            sb.AppendLine();
                        }
                        sb.Append(part);
                    }
                }
                return sb.ToString();

            default:
                return string.Empty;
        }
    }

    private static string SummarizeElement(JsonElement el, int maxChars)
    {
        string text = el.ValueKind == JsonValueKind.String
            ? el.GetString() ?? string.Empty
            : el.GetRawText();

        if (text.Length > maxChars)
        {
            return text[..maxChars] + "...";
        }

        return text;
    }

    private static string ReadString(JsonElement obj, string propertyName) =>
        obj.TryGetProperty(propertyName, out var el) && el.ValueKind == JsonValueKind.String
            ? el.GetString() ?? string.Empty
            : string.Empty;
}
