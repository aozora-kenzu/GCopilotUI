using System.Text.Json;

namespace GCopilotUI.Core.Models.Acp;

// Jenis pesan JSON-RPC 2.0 yang diterima dari stream NDJSON ACP
public enum AcpRpcMessageKind
{
    Unknown = 0,
    Response = 1,
    Notification = 2,
    InboundRequest = 3
}

// Representasi pesan JSON-RPC 2.0 yang sudah diparse dari satu baris NDJSON
public sealed class AcpRpcMessage
{
    public AcpRpcMessageKind Kind { get; init; }
    public string? IdKey { get; init; }
    public JsonElement? RawId { get; init; }
    public string Method { get; init; } = string.Empty;
    public JsonElement? Params { get; init; }
    public JsonElement? Result { get; init; }
    public AcpRpcError? Error { get; init; }
}

// Detail objek error pada respons JSON-RPC 2.0
public sealed class AcpRpcError
{
    public int Code { get; init; }
    public string Message { get; init; } = string.Empty;
    public string? Data { get; init; }
}
