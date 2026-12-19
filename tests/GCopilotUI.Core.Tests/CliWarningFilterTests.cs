using GCopilotUI.Core.Services;
using Xunit;

namespace GCopilotUI.Core.Tests;

public sealed class CliWarningFilterTests
{
    private const string WarningSentence =
        "Warning: Connected Connectors could not be loaded; existing local and self-hosted MCP servers remain available.";

    [Fact]
    public void FilterInitialChunk_WarningGluedToReply_StripsWarningAndKeepsReply()
    {
        var buffer = string.Empty;
        var decided = false;

        var result = CliWarningFilter.FilterInitialChunk(
            ref buffer, ref decided, WarningSentence + "Selamat malam. Ada yang bisa saya bantu?", out var stripped);

        Assert.True(stripped);
        Assert.True(decided);
        Assert.Equal("Selamat malam. Ada yang bisa saya bantu?", result);
    }

    [Fact]
    public void FilterInitialChunk_WarningOnly_ReturnsEmpty()
    {
        var buffer = string.Empty;
        var decided = false;

        var result = CliWarningFilter.FilterInitialChunk(ref buffer, ref decided, WarningSentence, out var stripped);

        Assert.True(stripped);
        Assert.Equal(string.Empty, result);
    }

    [Fact]
    public void FilterInitialChunk_WarningSplitAcrossChunks_BuffersUntilComplete()
    {
        var buffer = string.Empty;
        var decided = false;

        var first = CliWarningFilter.FilterInitialChunk(
            ref buffer, ref decided, "Warning: Connected Conn", out var strippedFirst);
        var second = CliWarningFilter.FilterInitialChunk(
            ref buffer, ref decided, "ectors could not be loaded; existing local and self-hosted MCP servers remain available. Halo!", out var strippedSecond);

        Assert.False(strippedFirst);
        Assert.Equal(string.Empty, first);
        Assert.True(strippedSecond);
        Assert.Equal("Halo!", second);
    }

    [Fact]
    public void FilterInitialChunk_NormalReply_PassesThroughUnchanged()
    {
        var buffer = string.Empty;
        var decided = false;

        var result = CliWarningFilter.FilterInitialChunk(
            ref buffer, ref decided, "Selamat malam. Ada yang bisa saya bantu?", out var stripped);

        Assert.False(stripped);
        Assert.True(decided);
        Assert.Equal("Selamat malam. Ada yang bisa saya bantu?", result);
    }

    [Fact]
    public void FilterInitialChunk_UnrelatedWarningText_PassesThroughUnchanged()
    {
        var buffer = string.Empty;
        var decided = false;

        var result = CliWarningFilter.FilterInitialChunk(
            ref buffer, ref decided, "Warning: your code has a bug on line 3.", out var stripped);

        Assert.False(stripped);
        Assert.Equal("Warning: your code has a bug on line 3.", result);
    }

    [Fact]
    public void FilterInitialChunk_AfterDecided_PassesThroughEvenIfWarningLike()
    {
        var buffer = string.Empty;
        var decided = true;

        var result = CliWarningFilter.FilterInitialChunk(ref buffer, ref decided, WarningSentence, out var stripped);

        Assert.False(stripped);
        Assert.Equal(WarningSentence, result);
    }

    [Fact]
    public void FilterInitialChunk_WhitespaceThenWarning_StripsWarning()
    {
        var buffer = string.Empty;
        var decided = false;

        var first = CliWarningFilter.FilterInitialChunk(ref buffer, ref decided, "  ", out _);
        var second = CliWarningFilter.FilterInitialChunk(ref buffer, ref decided, WarningSentence + "Siap.", out var stripped);

        Assert.Equal(string.Empty, first);
        Assert.True(stripped);
        Assert.Equal("Siap.", second);
    }
}
