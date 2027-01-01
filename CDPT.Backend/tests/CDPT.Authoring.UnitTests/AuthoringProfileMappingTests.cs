using CDPT.Authoring.Infrastructure.Profiles;
using CDPT.Contracts.Authoring;
using CDPT.Contracts.Settings;

namespace CDPT.Authoring.UnitTests;

public class AuthoringProfileMappingTests
{
    private static SettingParameterDto Parameter(string name, string type, string value, bool readOnly = false,
        IReadOnlyList<string>? options = null, string? resourceName = null, string? resourceType = null) =>
        new(name, name + " label", type, value, "General", name + " description", readOnly,
            options ?? [], resourceType, resourceName, resourceName is null ? null : [resourceName, "Other"]);

    private static BenchProfileDto ExistingProfile()
    {
        var instrument = new SettingResourceDto(
            "Scope-A",
            "Vendor.Scope",
            "Main Scope",
            [
                Parameter("Address", "string", "10.0.0.1", options: ["auto", "manual"]),
                Parameter("Serial", "string", "ABC", readOnly: true),
                Parameter("SMU", "resource", "SMU-A", resourceName: "SMU-A", resourceType: "Vendor.Source")
            ],
            Enabled: false);
        var dut = new SettingResourceDto("Dut-A", "Vendor.Dut", "Device Under Test",
            [Parameter("Model", "string", "X100")]);
        var connection = new SettingResourceDto("Path-A", "Vendor.Path", "Path A", [Parameter("From", "string", "A")]);
        return new BenchProfileDto("demo-live", true, [instrument], [dut], [connection]);
    }

    [Fact]
    public void ToDocument_RetainsConnectionsEnabledDisplayNameAndAllParameterMetadata()
    {
        var document = AuthoringProfileMapping.ToDocument(ExistingProfile());

        var instrument = Assert.Single(document.Instruments);
        Assert.Equal("Main Scope", instrument.DisplayName);
        Assert.False(instrument.Enabled);
        Assert.Equal(3, instrument.Parameters!.Count);
        Assert.Equal("auto", instrument.Parameters![0].Options[0]);
        Assert.Equal("Address description", instrument.Parameters[0].Description);
        Assert.Equal("ABC", instrument.Parameters[1].Value);
        Assert.True(instrument.Parameters[1].ReadOnly);
        Assert.Equal("SMU-A", instrument.Parameters[2].ResourceName);
        Assert.Equal("Vendor.Source", instrument.Parameters[2].ResourceTypeName);
        Assert.Equal(["SMU-A", "Other"], instrument.Parameters[2].ResourceCandidates);
        Assert.DoesNotContain("SMU", instrument.Settings.Keys);
        Assert.Equal("10.0.0.1", instrument.Settings["Address"]);
        Assert.Single(document.Dut);
        var connection = Assert.Single(document.Connections!);
        Assert.Equal("connection", connection.Kind);
        Assert.Equal("A", connection.Settings["From"]);
    }

    [Fact]
    public void ToSaveRequest_FullParametersUpdateValuesButCannotReplaceServerMetadataOrDropOmittedParameters()
    {
        var existing = ExistingProfile();
        var document = AuthoringProfileMapping.ToDocument(existing);
        var original = document.Instruments[0];
        var incoming = new[]
        {
            Parameter("Address", "attacker.type", "10.0.0.99", options: ["bad"], readOnly: false) with { DisplayName = "renamed", Description = "rewritten" },
            Parameter("SMU", "resource", "SMU-B", resourceName: "SMU-B", resourceType: "Vendor.Source"),
            Parameter("NewSetting", "string", "42", options: ["42"])
        };
        document = document with { Instruments = [original with { Parameters = incoming, DisplayName = "New name", Enabled = true }] };

        var request = AuthoringProfileMapping.ToSaveRequest(document, existing);

        var saved = Assert.Single(request.Instruments);
        Assert.Equal("New name", saved.DisplayName);
        Assert.True(saved.Enabled);
        Assert.Equal(["Address", "Serial", "SMU", "NewSetting"], saved.Parameters.Select(parameter => parameter.Name));
        var address = saved.Parameters.Single(parameter => parameter.Name == "Address");
        Assert.Equal("10.0.0.99", address.Value);
        Assert.Equal("Address label", address.DisplayName);
        Assert.Equal("string", address.TypeName);
        Assert.Equal("Address description", address.Description);
        Assert.Equal(["auto", "manual"], address.Options);
        var smu = saved.Parameters.Single(parameter => parameter.Name == "SMU");
        Assert.Equal("SMU-B", smu.Value);
        Assert.Equal("SMU-B", smu.ResourceName);
        Assert.Equal("Vendor.Source", smu.ResourceTypeName);
        Assert.True(saved.Parameters.Single(parameter => parameter.Name == "Serial").ReadOnly);
        Assert.Equal("42", saved.Parameters.Single(parameter => parameter.Name == "NewSetting").Value);
    }

    [Fact]
    public void ToSaveRequest_LegacyScalarSettingsUpdateOnlyScalarsAndPreserveResourceReferences()
    {
        var existing = ExistingProfile();
        var document = AuthoringProfileMapping.ToDocument(existing);
        var legacy = document.Instruments[0] with
        {
            Parameters = null,
            Settings = new Dictionary<string, string>
            {
                ["Address"] = "10.0.0.77",
                ["SMU"] = "SMU-EVIL",
                ["Serial"] = "tampered",
                ["Added"] = "true"
            }
        };
        document = document with { Instruments = [legacy] };

        var saved = Assert.Single(AuthoringProfileMapping.ToSaveRequest(document, existing).Instruments);

        Assert.Equal("10.0.0.77", saved.Parameters.Single(parameter => parameter.Name == "Address").Value);
        var smu = saved.Parameters.Single(parameter => parameter.Name == "SMU");
        Assert.Equal("SMU-A", smu.Value);
        Assert.Equal("SMU-A", smu.ResourceName);
        Assert.Equal("Vendor.Source", smu.ResourceTypeName);
        var serial = saved.Parameters.Single(parameter => parameter.Name == "Serial");
        Assert.Equal("tampered", serial.Value);
        Assert.True(serial.ReadOnly);
        Assert.Equal("bool", saved.Parameters.Single(parameter => parameter.Name == "Added").TypeName);
    }

    [Fact]
    public void ToSaveRequest_NullConnectionsFromLegacyClientPreservesThemWhileExplicitEmptyListClearsThem()
    {
        var existing = ExistingProfile();
        var document = AuthoringProfileMapping.ToDocument(existing);
        var legacy = document with { Instruments = [], Dut = [], ResultListeners = [], Connections = null };

        var preserved = AuthoringProfileMapping.ToSaveRequest(legacy, existing);
        var cleared = AuthoringProfileMapping.ToSaveRequest(legacy with { Connections = [] }, existing);

        var kept = Assert.Single(preserved.Connections);
        Assert.Equal("Path-A", kept.Name);
        Assert.NotSame(existing.Connections[0], kept);
        Assert.Empty(cleared.Connections);
    }

    [Fact]
    public void ToSaveRequest_NewProfileInfersScalarTypesOnlyWhenThereIsNoExistingMetadata()
    {
        var document = new AuthoringProfileDocument("new", "new", "1.0", "", "Bench",
            [new AuthoringProfileResource("instrument", "new", "Vendor.New", "New instrument",
                new Dictionary<string, string> { ["Enabled"] = "true", ["Gain"] = "3", ["Delay"] = "12.5", ["Label"] = "text" })],
            [], [], []);

        var created = Assert.Single(AuthoringProfileMapping.ToSaveRequest(document, null).Instruments);

        Assert.Equal("true", created.Parameters.Single(parameter => parameter.Name == "Enabled").Value);
        Assert.Equal("bool", created.Parameters.Single(parameter => parameter.Name == "Enabled").TypeName);
        Assert.Equal("int", created.Parameters.Single(parameter => parameter.Name == "Gain").TypeName);
        Assert.Equal("double", created.Parameters.Single(parameter => parameter.Name == "Delay").TypeName);
        Assert.Equal("string", created.Parameters.Single(parameter => parameter.Name == "Label").TypeName);
    }
}
