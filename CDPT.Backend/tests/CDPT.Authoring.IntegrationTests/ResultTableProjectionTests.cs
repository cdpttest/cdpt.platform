using System.Text.Json;
using CDPT.Contracts.Execution;
using CDPT.Runner.Host.Engine.Results;
using OpenTap;
using EngineResultColumn = OpenTap.ResultColumn;

namespace CDPT.Authoring.IntegrationTests;

public sealed class ResultTableProjectionTests
{
    private static ResultTable StandardTable() => new("NumericTest",
    [
        new EngineResultColumn("Result name", new[] { "Voltage" }),
        new EngineResultColumn("Result value", new object[] { 12.5 }),
        new EngineResultColumn("Lower limit", new object[] { 10.0 }),
        new EngineResultColumn("Higher limit", new object[] { 13.0 }),
        new EngineResultColumn("Result unit", new[] { "V" }),
        new EngineResultColumn("Result verdict", new[] { "Pass" }),
        new EngineResultColumn("Duration", new[] { 15L }),
        new EngineResultColumn("Flag", new[] { true }),
    ]);

    [Fact]
    public void Project_keeps_typed_raw_and_semantics_when_display_hides_verdict()
    {
        var options = ResultDisplayOptionsLoader.Parse(JsonDocument.Parse("""
        {"Default":"standard-measurement","Tables":{"NUMERICTEST":{"Columns":[
          {"Source":"duration","Title":"Elapsed"},
          {"Source":"missing"},
          {"Source":"Result value","Title":"Measured"}
        ]}}}
        """).RootElement);
        var runId = Guid.NewGuid();
        var id = Guid.NewGuid().ToString("N");
        var projection = ResultTableProjector.Project(StandardTable(), runId, Guid.NewGuid(), "Numeric", options, resultId: id);
        var snapshot = projection.Snapshot;
        Assert.Equal("2.0", snapshot.SchemaVersion);
        Assert.Equal(id, snapshot.ResultId);
        Assert.Equal(8, snapshot.Columns.Count);
        Assert.Equal(ResultValueKinds.Number, snapshot.Columns[1].ValueKind);
        Assert.Equal(12.5, snapshot.Rows[0][1].Number);
        Assert.Equal("15", snapshot.Rows[0][6].IntegerText);
        Assert.True(snapshot.Rows[0][7].Boolean);
        Assert.Equal(["Elapsed", "Measured"], snapshot.Display.Columns.Select(c => c.Title));
        Assert.Equal("Measured", snapshot.Display.Columns[1].Title);
        Assert.Equal(12.5, snapshot.Display.Rows[0][snapshot.Display.Columns[1].Key].Number);
        Assert.DoesNotContain("Result verdict", snapshot.Display.Columns.Select(c => c.Title));
        Assert.Equal("Pass", snapshot.SemanticMeasurements!.Single().Verdict);
        Assert.Equal(12.5, snapshot.SemanticMeasurements!.Single().Value.Number);
        Assert.Single(projection.Warnings);
        Assert.Equal("Pass", projection.LegacyRows.Single().Verdict);
    }

    [Fact]
    public void Default_all_uses_raw_columns_and_nonstandard_tables_stay_tabular()
    {
        var table = new ResultTable("SpectrumCapture", new[]
        {
            new EngineResultColumn("Frequency", new[] { 2.5, 3.5 }),
            new EngineResultColumn("Quality", new[] { "Good", "Bad" })
        });
        var all = ResultTableProjector.Project(table, Guid.NewGuid(), null, "Capture", new ResultDisplayOptions { Default = "all" }).Snapshot;
        Assert.Equal(ResultTableSchema.TableRenderer, all.Display.Renderer);
        Assert.Equal(2, all.Display.Columns.Count);
        Assert.Equal(ResultValueKinds.Number, all.Display.Columns[0].ValueKind);
        Assert.Null(all.SemanticMeasurements);
        Assert.Equal("c0", all.Display.Columns[0].Key);
    }

    [Fact]
    public void Standard_measurement_rule_targets_per_run_guid_tables_without_changing_semantics()
    {
        var options = ResultDisplayOptionsLoader.Parse(JsonDocument.Parse("""
        {"Default":"standard-measurement","Tables":{"standardmeasurement":{"Columns":[
          {"Source":"Result value","Title":"Reading"},
          {"Source":"Result name","Title":"Measurement"}
        ]}}}
        """).RootElement);
        var first = ResultTableProjector.Project(StandardTable(), Guid.NewGuid(), Guid.NewGuid(), "Source", options);
        var second = ResultTableProjector.Project(new ResultTable("StdResultanother-run-guid", StandardTable().Columns.Select(c => c).ToArray()),
            Guid.NewGuid(), Guid.NewGuid(), "Source2", options);

        foreach (var snapshot in new[] { first.Snapshot, second.Snapshot })
        {
            Assert.Equal(["Reading", "Measurement"], snapshot.Display.Columns.Select(c => c.Title));
            Assert.Equal([12.5, "Voltage"], snapshot.Display.Rows[0].Values.Select(cell => cell.Kind == ResultValueKinds.Number ? (object?)cell.Number : cell.Text));
            Assert.Equal("Pass", snapshot.SemanticMeasurements!.Single().Verdict);
            Assert.Equal(12.5, snapshot.SemanticMeasurements!.Single().Value.Number);
            Assert.Equal(10.0, snapshot.SemanticMeasurements!.Single().Low!.Number);
            Assert.Equal(13.0, snapshot.SemanticMeasurements!.Single().High!.Number);
            Assert.Equal("V", snapshot.SemanticMeasurements!.Single().Unit);
        }
        Assert.Empty(first.Warnings);
        Assert.Empty(second.Warnings);
    }

    [Fact]
    public void Default_standard_measurement_preserves_compact_legacy_columns_without_comment()
    {
        var table = new ResultTable("NumericTest", new[]
        {
            new EngineResultColumn("Result verdict", new[] { "Pass" }),
            new EngineResultColumn("Result name", new[] { "Voltage" }),
            new EngineResultColumn("Result unit", new[] { "V" }),
            new EngineResultColumn("Result value", new object[] { 12.5 }),
            new EngineResultColumn("Lower limit", new object[] { 10.0 }),
            new EngineResultColumn("Higher limit", new object[] { 13.0 }),
            new EngineResultColumn("Result comment", new[] { "A longer description" }),
            new EngineResultColumn("Duration", new[] { 15L }),
        });
        var snapshot = ResultTableProjector.Project(table, Guid.NewGuid(), null, "Numeric", new ResultDisplayOptions()).Snapshot;
        Assert.Equal(ResultTableSchema.MeasurementRenderer, snapshot.Display.Renderer);
        Assert.Equal(["Result Name", "Result", "Low", "High", "Unit", "Verdict"], snapshot.Display.Columns.Select(c => c.Title));
        Assert.Equal(ResultSemanticRoles.Comment, snapshot.Columns[6].Role);
        Assert.Equal("A longer description", snapshot.Rows[0][6].Text);
        Assert.Equal("Pass", snapshot.SemanticMeasurements!.Single().Verdict);
    }

    [Theory]
    [InlineData("{}", new[] { "Result Name", "Result", "Low", "High", "Unit", "Verdict" })]
    [InlineData("{\"Default\":\"standard-measurement\",\"Tables\":{\"standardmeasurement\":{\"Columns\":[{\"Source\":\"Result value\",\"Title\":\"Reading\"},{\"Source\":\"Result name\",\"Title\":\"Measurement\"}]}}}", new[] { "Reading", "Measurement" })]
    public void Effective_default_columns_use_the_same_display_contract_as_published_tables(string json, string[] titles)
    {
        var options = ResultDisplayOptionsLoader.Parse(JsonDocument.Parse(json).RootElement);
        var defaults = ResultTableProjector.DescribeDefaults(options);

        Assert.Equal("standard-measurement", defaults.DefaultMode);
        Assert.Equal(titles, defaults.Columns.Select(column => column.Title));
        Assert.Equal(Enumerable.Range(0, titles.Length).Select(index => $"default-c{index}"), defaults.Columns.Select(column => column.Key));
        Assert.Equal("Number", defaults.Columns.Single(column => column.Role == "Value").ValueKind);
        Assert.Equal("Text", defaults.Columns.Single(column => column.Role == "Name").ValueKind);
        Assert.Equal(titles.Contains("Verdict"), defaults.Columns.Any(column => column.Role == "Verdict"));
    }

    [Fact]
    public void Non_measurement_default_display_does_not_invent_columns()
    {
        var defaults = ResultTableProjector.DescribeDefaults(new ResultDisplayOptions { Default = "all" });
        Assert.Equal("all", defaults.DefaultMode);
        Assert.Empty(defaults.Columns);
    }

    [Theory]
    [InlineData("{\"Default\":\"bad\"}")]
    [InlineData("{\"Tables\":{\"X\":{\"Columns\":[]}}}")]
    [InlineData("{\"Tables\":{\"X\":{\"Columns\":[{\"Source\":\"A\"},{\"Source\":\"a\"}]}}}")]
    [InlineData("{\"Tables\":{\"X\":{\"Columns\":[{\"Title\":\"A\"}]}}}")]
    public void Invalid_configuration_fails_with_path(string json)
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            ResultDisplayOptionsLoader.Parse(JsonDocument.Parse(json).RootElement));
        Assert.Contains("Runner:ResultDisplay", error.Message);
    }
}
