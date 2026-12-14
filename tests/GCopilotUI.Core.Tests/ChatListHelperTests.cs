using GCopilotUI.Core.Services;
using Xunit;

namespace GCopilotUI.Core.Tests;

public sealed class ChatListHelperTests
{
    [Fact]
    public void TryContinueList_NumberedListLine_InsertsIncrementedNumber()
    {
        const string input = "1. First item";
        var handled = ChatListHelper.TryContinueList(input, input.Length, out var updated, out var caret);

        Assert.True(handled);
        Assert.Equal("1. First item\n2. ", updated);
        Assert.Equal(updated.Length, caret);
    }

    [Fact]
    public void TryContinueList_IndentedBulletLine_PreservesIndentAndMarker()
    {
        const string input = "  - Bullet one";
        var handled = ChatListHelper.TryContinueList(input, input.Length, out var updated, out var caret);

        Assert.True(handled);
        Assert.Equal("  - Bullet one\n  - ", updated);
        Assert.Equal(updated.Length, caret);
    }

    [Fact]
    public void TryContinueList_EmptyMarkerLine_ExitsListCleanly()
    {
        const string input = "1. First\n2. ";
        var handled = ChatListHelper.TryContinueList(input, input.Length, out var updated, out var caret);

        Assert.True(handled);
        Assert.Equal("1. First\n", updated);
        Assert.Equal("1. First\n".Length, caret);
    }

    [Fact]
    public void TryContinueList_NormalProseLine_ReturnsFalse()
    {
        const string input = "Hello Copilot";
        var handled = ChatListHelper.TryContinueList(input, input.Length, out var updated, out var caret);

        Assert.False(handled);
        Assert.Equal(input, updated);
        Assert.Equal(input.Length, caret);
    }
}
