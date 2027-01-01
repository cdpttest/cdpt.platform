using CDPT.Contracts.Settings;

namespace CDPT.Authoring.UnitTests;

public class SettingResourceReferenceTests
{
    [Theory]
    [InlineData("DUT-2", "DUT-1", "DUT-2")]
    [InlineData("", "DUT-1", "DUT-1")]
    [InlineData("DUT-2", null, "DUT-2")]
    [InlineData("DUT-2", "DUT-2", "DUT-2")]
    [InlineData("", "", null)]
    [InlineData("  ", null, null)]
    public void ResolveName_PrefersUiSelectionAndFallsBackToReference(
        string value,
        string? resourceName,
        string? expected)
    {
        var parameter = new SettingParameterDto(
            "DutInformation",
            "DUT",
            "resource",
            value,
            null,
            null,
            false,
            [],
            "DutInformation",
            resourceName);

        Assert.Equal(expected, SettingResourceReference.ResolveName(parameter));
    }
}
