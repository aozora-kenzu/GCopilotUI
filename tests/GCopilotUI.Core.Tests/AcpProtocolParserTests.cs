using System.Text.Json;
using GCopilotUI.Core.Models.Acp;
using GCopilotUI.Core.Services;
using Xunit;

namespace GCopilotUI.Core.Tests;

public sealed class AcpProtocolParserTests
{
    [Fact]
    public void TryParseRpcLine_ParsesNotificationResponseAndInboundRequest()
    {
        var notifLine = """{"jsonrpc":"2.0","method":"session/update","params":{"sessionId":"s1"}}""";
        Assert.True(AcpProtocolParser.TryParseRpcLine(notifLine, out var notif));
        Assert.NotNull(notif);
        Assert.Equal(AcpRpcMessageKind.Notification, notif.Kind);
        Assert.Equal("session/update", notif.Method);

        var respLine = """{"jsonrpc":"2.0","id":7,"result":{"sessionId":"s1"}}""";
        Assert.True(AcpProtocolParser.TryParseRpcLine(respLine, out var resp));
        Assert.NotNull(resp);
        Assert.Equal(AcpRpcMessageKind.Response, resp.Kind);
        Assert.Equal("7", resp.IdKey);
        Assert.True(resp.Result.HasValue);

        var reqLine = """{"jsonrpc":"2.0","id":"perm-1","method":"session/request_permission","params":{"sessionId":"s1"}}""";
        Assert.True(AcpProtocolParser.TryParseRpcLine(reqLine, out var req));
        Assert.NotNull(req);
        Assert.Equal(AcpRpcMessageKind.InboundRequest, req.Kind);
        Assert.Equal("perm-1", req.IdKey);
        Assert.Equal("session/request_permission", req.Method);

        Assert.False(AcpProtocolParser.TryParseRpcLine("not json at all", out _));
        Assert.False(AcpProtocolParser.TryParseRpcLine("   ", out _));
    }

    [Fact]
    public void ParseSessionUpdate_ParsesMessageAndThoughtChunks()
    {
        using var msgDoc = JsonDocument.Parse("""
        {
          "sessionId": "sess-1",
          "update": {
            "sessionUpdate": "agent_message_chunk",
            "content": { "type": "text", "text": "Hello from Copilot!" }
          }
        }
        """);

        var msgUpdate = AcpProtocolParser.ParseSessionUpdate(msgDoc.RootElement);
        Assert.NotNull(msgUpdate);
        Assert.Equal("sess-1", msgUpdate.SessionId);
        Assert.Equal(AcpSessionUpdateKind.AgentMessageChunk, msgUpdate.Kind);
        Assert.Equal("Hello from Copilot!", msgUpdate.TextDelta);

        using var thoughtDoc = JsonDocument.Parse("""
        {
          "sessionId": "sess-1",
          "update": {
            "sessionUpdate": "agent_thought_chunk",
            "content": [{ "type": "text", "text": "Analyzing files..." }]
          }
        }
        """);

        var thoughtUpdate = AcpProtocolParser.ParseSessionUpdate(thoughtDoc.RootElement);
        Assert.NotNull(thoughtUpdate);
        Assert.Equal(AcpSessionUpdateKind.AgentThoughtChunk, thoughtUpdate.Kind);
        Assert.Equal("Analyzing files...", thoughtUpdate.TextDelta);
    }

    [Fact]
    public void ParseSessionUpdate_ParsesToolCallAndToolCallUpdate()
    {
        using var doc = JsonDocument.Parse("""
        {
          "sessionId": "sess-2",
          "update": {
            "sessionUpdate": "tool_call_update",
            "toolCallId": "tc-99",
            "title": "Run dotnet test",
            "kind": "execute",
            "status": "completed",
            "rawInput": { "command": "dotnet test" },
            "rawOutput": "Passed 12 tests"
          }
        }
        """);

        var update = AcpProtocolParser.ParseSessionUpdate(doc.RootElement);
        Assert.NotNull(update);
        Assert.Equal(AcpSessionUpdateKind.ToolCallUpdate, update.Kind);
        Assert.NotNull(update.ToolCall);
        Assert.Equal("tc-99", update.ToolCall.ToolCallId);
        Assert.Equal("Run dotnet test", update.ToolCall.Title);
        Assert.Equal("execute", update.ToolCall.Kind);
        Assert.Equal("completed", update.ToolCall.Status);
        Assert.Contains("dotnet test", update.ToolCall.InputSummary);
        Assert.Contains("Passed 12 tests", update.ToolCall.OutputSummary);
    }

    [Fact]
    public void ParseSessionUpdate_ParsesAvailableCommandsUpdate()
    {
        using var doc = JsonDocument.Parse("""
        {
          "sessionId": "sess-3",
          "update": {
            "sessionUpdate": "available_commands_update",
            "availableCommands": [
              { "name": "plan", "description": "Build a step-by-step plan", "input": { "hint": "<task>" } },
              { "name": "/review", "description": "Review workspace diff" }
            ]
          }
        }
        """);

        var update = AcpProtocolParser.ParseSessionUpdate(doc.RootElement);
        Assert.NotNull(update);
        Assert.Equal(AcpSessionUpdateKind.AvailableCommandsUpdate, update.Kind);
        Assert.Equal(2, update.AvailableCommands.Count);
        Assert.Equal("/plan", update.AvailableCommands[0].SlashName);
        Assert.Equal("<task>", update.AvailableCommands[0].InputHint);
        Assert.Equal("/review", update.AvailableCommands[1].SlashName);
    }

    [Fact]
    public void ParsePermissionRequest_AndBuildPermissionResponseJson_ResolvesOptionsAccurately()
    {
        var line = """
        {
          "jsonrpc": "2.0",
          "id": 42,
          "method": "session/request_permission",
          "params": {
            "sessionId": "sess-4",
            "toolCall": {
              "toolCallId": "tc-1",
              "title": "Edit src/Program.cs",
              "kind": "edit",
              "locations": [{ "path": "src/Program.cs" }]
            },
            "options": [
              { "optionId": "opt-once", "name": "Allow once", "kind": "allow_once" },
              { "optionId": "opt-always", "name": "Allow for session", "kind": "allow_always" },
              { "optionId": "opt-deny", "name": "Reject", "kind": "reject_once" }
            ]
          }
        }
        """;

        Assert.True(AcpProtocolParser.TryParseRpcLine(line, out var rpc));
        Assert.NotNull(rpc);
        Assert.True(rpc.Params.HasValue);
        Assert.True(rpc.RawId.HasValue);

        var req = AcpProtocolParser.ParsePermissionRequest(rpc.IdKey!, rpc.RawId, rpc.Params.Value);
        Assert.NotNull(req);
        Assert.Equal("Edit src/Program.cs", req.ToolCall.Title);
        Assert.Contains("src/Program.cs", req.ToolCall.Locations);
        Assert.Equal(3, req.Options.Count);

        var allowOnceJson = AcpProtocolParser.BuildPermissionResponseJson(
            rpc.RawId.Value,
            req,
            AcpPermissionDecision.SelectOption(AcpPermissionDecisionKind.AllowOnce, null));
        Assert.Contains("\"id\":42", allowOnceJson);
        Assert.Contains("\"optionId\":\"opt-once\"", allowOnceJson);

        var denyJson = AcpProtocolParser.BuildPermissionResponseJson(
            rpc.RawId.Value,
            req,
            AcpPermissionDecision.SelectOption(AcpPermissionDecisionKind.Deny, null));
        Assert.Contains("\"optionId\":\"opt-deny\"", denyJson);

        var cancelJson = AcpProtocolParser.BuildPermissionResponseJson(
            rpc.RawId.Value,
            req,
            AcpPermissionDecision.Cancelled());
        Assert.Contains("\"outcome\":\"cancelled\"", cancelJson);
    }
}
