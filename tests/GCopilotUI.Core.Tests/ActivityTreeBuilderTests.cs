using GCopilotUI.Core.Services;
using Xunit;

namespace GCopilotUI.Core.Tests;

public sealed class ActivityTreeBuilderTests
{
    [Theory]
    [InlineData(0.4, "< 1s")]
    [InlineData(14.2, "14s")]
    [InlineData(60.0, "1m")]
    [InlineData(84.0, "1m 24s")]
    [InlineData(3660.0, "1h 1m")]
    public void FormatDuration_ProducesCompactAntigravityStrings(double seconds, string expected)
    {
        Assert.Equal(expected, ActivityTreeBuilder.FormatDuration(seconds));
    }

    [Fact]
    public void ClassifyToolAction_MapsViewingSearchingEditingAndCommands()
    {
        var viewed = ActivityTreeBuilder.ClassifyToolAction(@"Viewing C:\Work\src\AcpClientService.cs", "read");
        Assert.Equal("Analyzed", viewed.Verb);
        Assert.Equal("AcpClientService.cs", viewed.Target);
        Assert.Equal("explored", viewed.Category);

        var searched = ActivityTreeBuilder.ClassifyToolAction("Searching for 'TrySave'", "search");
        Assert.Equal("Searched", searched.Verb);
        Assert.Equal("'TrySave'", searched.Target);
        Assert.Equal("explored", searched.Category);

        var edited = ActivityTreeBuilder.ClassifyToolAction("apply_patch", "edit");
        Assert.Equal("Edited", edited.Verb);
        Assert.Equal("apply_patch", edited.Target);
        Assert.Equal("edited", edited.Category);

        var ran = ActivityTreeBuilder.ClassifyToolAction("git status --short", "execute");
        Assert.Equal("Ran", ran.Verb);
        Assert.Equal("git status --short", ran.Target);
        Assert.Equal("ran", ran.Category);
    }

    [Fact]
    public void BuildGroupSummary_CombinesCategoriesHumanReadable()
    {
        Assert.Equal(
            "Explored files, ran command",
            ActivityTreeBuilder.BuildGroupSummary(["explored", "explored", "ran"], 3));

        Assert.Equal(
            "Edited file, ran commands",
            ActivityTreeBuilder.BuildGroupSummary(["edited", "ran", "ran"], 3));

        Assert.Equal(
            "2 agent steps",
            ActivityTreeBuilder.BuildGroupSummary(["other", "other"], 2));
    }
}
