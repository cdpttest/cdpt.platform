using CDPT.Runner.Host.Authoring;

namespace CDPT.Authoring.IntegrationTests;

public sealed class ResourceSelectionTests
{
    [Theory]
    [InlineData("InstDemo2")]
    [InlineData(" InstDemo2 ")]
    [InlineData("First, Second")]
    [InlineData("[\"First\"]")]
    [InlineData("[\"not-json\"]")]
    [InlineData("[1]")]
    [InlineData("[{\"name\":\"First\"}]")]
    public void HasExplicitValue_AcceptsNonEmptySelection(string value) =>
        Assert.True(ResourceSelection.HasExplicitValue(value));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("[]")]
    [InlineData("[ ]")]
    [InlineData("[\"\"]")]
    [InlineData("[\" \", null]")]
    [InlineData("[")]
    [InlineData("[\"unterminated]")]
    [InlineData(",")]
    [InlineData(" , ")]
    public void HasExplicitValue_RejectsBlankOrMalformedSelection(string? value) =>
        Assert.False(ResourceSelection.HasExplicitValue(value));
}
