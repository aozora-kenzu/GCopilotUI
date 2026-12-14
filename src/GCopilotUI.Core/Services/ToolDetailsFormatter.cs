using System.Text;
using System.Text.Json;

namespace GCopilotUI.Core.Services;

// Memformat payload rawInput dan rawOutput dari tool call ACP menjadi teks bertahap yang bersih dan mudah dibaca
public static class ToolDetailsFormatter
{
    private static readonly JsonSerializerOptions PrettyJsonOptions = new()
    {
        WriteIndented = true
    };

    public static string FormatInputElement(JsonElement el, int maxLength = 1600)
    {
        var formatted = FormatInputCore(el);
        return TruncateClean(NormalizeNewlines(formatted).Trim(), maxLength);
    }

    public static string FormatOutputElement(JsonElement el, int maxLength = 2800)
    {
        var formatted = FormatOutputCore(el);
        return TruncateClean(NormalizeNewlines(formatted).Trim(), maxLength);
    }

    public static string FormatRawFallback(string? raw, bool isOutput, int maxLength = 2800)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var trimmed = raw.Trim();
        if (trimmed.StartsWith('{') || trimmed.StartsWith('[') || trimmed.StartsWith('"'))
        {
            try
            {
                using var doc = JsonDocument.Parse(trimmed);
                return isOutput
                    ? FormatOutputElement(doc.RootElement, maxLength)
                    : FormatInputElement(doc.RootElement, maxLength);
            }
            catch (JsonException)
            {
                // Bukan JSON utuh (mis. sudah dipotong atau teks biasa)
            }
        }

        return TruncateClean(NormalizeNewlines(trimmed).Trim(), maxLength);
    }

    private static string FormatInputCore(JsonElement el)
    {
        if (el.ValueKind == JsonValueKind.String)
        {
            return el.GetString() ?? string.Empty;
        }

        if (el.ValueKind != JsonValueKind.Object)
        {
            return el.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined
                ? string.Empty
                : SerializePretty(el);
        }

        var sb = new StringBuilder();

        if (TryGetNonEmptyString(el, "command", out var command))
        {
            sb.Append("$ ").AppendLine(command);
            if (TryGetNonEmptyString(el, "description", out var desc))
            {
                sb.Append("Description: ").AppendLine(desc);
            }

            if (TryGetNonEmptyString(el, "cwd", out var cwd) ||
                TryGetNonEmptyString(el, "workingDirectory", out cwd))
            {
                sb.Append("Working Dir: ").AppendLine(cwd);
            }

            return sb.ToString();
        }

        if (TryGetNonEmptyString(el, "path", out var path) ||
            TryGetNonEmptyString(el, "file_path", out path) ||
            TryGetNonEmptyString(el, "filePath", out path))
        {
            sb.Append("Path: ").AppendLine(path);

            if (TryGetNonEmptyString(el, "pattern", out var pattern))
            {
                sb.Append("Pattern: ").AppendLine(pattern);
            }

            if (TryGetNonEmptyString(el, "query", out var query))
            {
                sb.Append("Query: ").AppendLine(query);
            }

            if (el.TryGetProperty("view_range", out var rangeEl) && rangeEl.ValueKind == JsonValueKind.Array)
            {
                sb.Append("Range: ").AppendLine(rangeEl.GetRawText());
            }

            return sb.ToString();
        }

        if (TryGetNonEmptyString(el, "patch", out var patchText))
        {
            return patchText;
        }

        if (TryGetNonEmptyString(el, "input", out var inputStr))
        {
            return inputStr;
        }

        var hasComplexProperty = false;
        foreach (var prop in el.EnumerateObject())
        {
            if (prop.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
            {
                hasComplexProperty = true;
                break;
            }
        }

        if (!hasComplexProperty)
        {
            foreach (var prop in el.EnumerateObject())
            {
                if (prop.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
                {
                    continue;
                }

                var val = prop.Value.ValueKind == JsonValueKind.String
                    ? prop.Value.GetString()
                    : prop.Value.GetRawText();

                if (!string.IsNullOrWhiteSpace(val))
                {
                    sb.Append(prop.Name).Append(": ").AppendLine(val);
                }
            }

            if (sb.Length > 0)
            {
                return sb.ToString();
            }
        }

        return SerializePretty(el);
    }

    private static string FormatOutputCore(JsonElement el)
    {
        if (el.ValueKind == JsonValueKind.String)
        {
            return el.GetString() ?? string.Empty;
        }

        if (el.ValueKind == JsonValueKind.Array)
        {
            var extracted = ExtractTextBlocks(el);
            return string.IsNullOrWhiteSpace(extracted) ? SerializePretty(el) : extracted;
        }

        if (el.ValueKind != JsonValueKind.Object)
        {
            return el.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined
                ? string.Empty
                : SerializePretty(el);
        }

        // Tangani payload error tool standar {"message":"...","code":"failure"}
        if (TryGetNonEmptyString(el, "message", out var errMessage) &&
            TryGetNonEmptyString(el, "code", out var errCode))
        {
            return $"Error ({errCode}): {errMessage}";
        }

        var hasContent = TryGetNormalizedString(el, "content", out var content);
        var hasDetailed = TryGetNormalizedString(el, "detailedContent", out var detailed);

        if (hasContent && hasDetailed)
        {
            if (!string.Equals(content, detailed, StringComparison.Ordinal))
            {
                return $"{content}\n\n{detailed}";
            }

            return content;
        }

        if (hasContent)
        {
            return content;
        }

        if (hasDetailed)
        {
            return detailed;
        }

        if (TryGetNormalizedString(el, "outputPreview", out var preview))
        {
            return preview;
        }

        if (el.TryGetProperty("contents", out var contentsEl))
        {
            var fromContents = ExtractTextBlocks(contentsEl);
            if (!string.IsNullOrWhiteSpace(fromContents))
            {
                return fromContents;
            }
        }

        if (TryGetNormalizedString(el, "text", out var text) ||
            TryGetNormalizedString(el, "output", out text) ||
            TryGetNormalizedString(el, "message", out text))
        {
            return text;
        }

        return SerializePretty(el);
    }

    private static string ExtractTextBlocks(JsonElement el)
    {
        if (el.ValueKind == JsonValueKind.String)
        {
            return el.GetString() ?? string.Empty;
        }

        if (el.ValueKind == JsonValueKind.Object)
        {
            if (TryGetNormalizedString(el, "text", out var t))
            {
                return t;
            }

            if (TryGetNormalizedString(el, "outputPreview", out var preview))
            {
                return preview;
            }

            if (el.TryGetProperty("content", out var nested))
            {
                return ExtractTextBlocks(nested);
            }

            return string.Empty;
        }

        if (el.ValueKind == JsonValueKind.Array)
        {
            var sb = new StringBuilder();
            foreach (var item in el.EnumerateArray())
            {
                var part = ExtractTextBlocks(item);
                if (!string.IsNullOrWhiteSpace(part))
                {
                    if (sb.Length > 0)
                    {
                        sb.AppendLine();
                    }

                    sb.Append(part.TrimEnd());
                }
            }

            return sb.ToString();
        }

        return string.Empty;
    }

    private static string SerializePretty(JsonElement el)
    {
        try
        {
            return JsonSerializer.Serialize(el, PrettyJsonOptions);
        }
        catch
        {
            return el.GetRawText();
        }
    }

    private static bool TryGetNonEmptyString(JsonElement obj, string propName, out string value)
    {
        if (obj.TryGetProperty(propName, out var el) && el.ValueKind == JsonValueKind.String)
        {
            var s = el.GetString();
            if (!string.IsNullOrWhiteSpace(s))
            {
                value = s.Trim();
                return true;
            }
        }

        value = string.Empty;
        return false;
    }

    private static bool TryGetNormalizedString(JsonElement obj, string propName, out string value)
    {
        if (obj.TryGetProperty(propName, out var el) && el.ValueKind == JsonValueKind.String)
        {
            var normalized = NormalizeNewlines(el.GetString() ?? string.Empty).Trim('\r', '\n', ' ');
            if (!string.IsNullOrWhiteSpace(normalized))
            {
                value = normalized;
                return true;
            }
        }

        value = string.Empty;
        return false;
    }

    private static string NormalizeNewlines(string value) =>
        value.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    private static string TruncateClean(string value, int maxLength)
    {
        if (string.IsNullOrEmpty(value) || value.Length <= maxLength)
        {
            return value;
        }

        return value[..maxLength].TrimEnd() + "\n... (truncated)";
    }
}
