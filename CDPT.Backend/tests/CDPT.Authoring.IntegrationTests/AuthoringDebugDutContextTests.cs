using System.Text.Json;
using System.Text.Json.Nodes;
using CDPT.DutContext.Sdk;
using CDPT.Runner.Host;
using CDPT.Runner.Host.Engine;
using OpenTap;

namespace CDPT.Authoring.IntegrationTests;

[Collection("OpenTap serial")]
public sealed class AuthoringDebugDutContextTests
{
    private const string ValidContext = """
        {
          "schemaVersion": "1.0",
          "snapshotId": "authoring-debug-001",
          "serialNumber": "DEBUG-SN",
          "productCode": "DEBUG",
          "source": "AuthoringDebugConfig",
          "upstreamRevision": null,
          "retrievedAt": "2026-12-30T00:00:00Z",
          "attributes": {
            "LotNo": "DEBUG-LOT",
            "RetryCount": 3,
            "Enabled": true,
            "Tags": ["alpha", "beta"],
            "Calibration": { "Offset": 1.25 }
          }
        }
        """;

    [Fact]
    public void ConfiguredSnapshot_IsPublishedToTheRunParameterAndReadableThroughSdk()
    {
        var snapshot = AuthoringDebugDutContext.Parse(ValidContext);
        var run = new TestPlanRun(new TestPlan(), Array.Empty<IResultListener>(), DateTime.UtcNow, 0, false);

        RunContextApplier.ApplyRunParameters(run, snapshot);

        var context = RunDutContext.For(run);
        Assert.Equal("1.0", context.SchemaVersion);
        Assert.Equal("authoring-debug-001", context.SnapshotId);
        Assert.Equal("DEBUG-SN", context.SerialNumber);
        Assert.Equal("DEBUG", context.ProductCode);
        Assert.Equal("AuthoringDebugConfig", context.Source);
        Assert.Null(context.UpstreamRevision);
        Assert.Equal("DEBUG-LOT", context.RequiredString("LotNo"));
        Assert.Equal(3, context.Required<int>("RetryCount"));
        Assert.True(context.Required<bool>("Enabled"));
        Assert.Equal(new[] { "alpha", "beta" }, context.Required<string[]>("Tags"));
        Assert.Equal(1.25, context.Required<JsonElement>("Calibration").GetProperty("Offset").GetDouble());
        Assert.Equal("DEBUG-LOT", context.Attributes["LotNo"].GetString());
    }

    [Fact]
    public void RunMetadata_MatchesExecutionShapeWithoutLegacyFlatFields()
    {
        var snapshot = AuthoringDebugDutContext.Parse(ValidContext);

        var metadata = RunContextApplier.BuildResultMetadata(snapshot);

        Assert.Equal(new[] { "SerialNumber", "ProductCode" }, metadata.Select(item => item.Name));
        Assert.All(metadata, item => Assert.Equal("CDPT", item.Group));
        Assert.DoesNotContain(metadata, item => item.Name is "LotNo" or "StationType" or "TesterId");
    }

    [Fact]
    public void DisabledContext_IsIgnoredEvenWhenMalformed()
    {
        var options = new AuthoringDebugContextOptions
        {
            UseConfiguredContext = false,
            ContextJson = "{ this is not JSON"
        };

        Assert.Null(AuthoringDebugDutContext.Resolve(options));
    }

    [Fact]
    public void EnabledContext_FromLoader_IsReadableThroughSdk()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cdpt-debug-context-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, $$"""
                {
                  "Runner": {
                    "RunContext": {
                      "AuthoringDebug": {
                        "UseConfiguredContext": true,
                        "Context": {{ValidContext}}
                      }
                    }
                  }
                }
                """);

            var options = RunnerContextOptionsLoader.Load(path).AuthoringDebug;
            var snapshot = AuthoringDebugDutContext.Resolve(options);
            var run = new TestPlanRun(new TestPlan(), Array.Empty<IResultListener>(), DateTime.UtcNow, 0, false);
            RunContextApplier.ApplyRunParameters(run, snapshot!);
            var context = RunDutContext.For(run);

            Assert.True(options.UseConfiguredContext);
            Assert.Equal("DEBUG-SN", context.SerialNumber);
            Assert.Equal("DEBUG-LOT", context.RequiredString("LotNo"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void EnabledContext_IgnoresLegacyFlatFieldsAndRequiresContext()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cdpt-debug-context-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, """
                {
                  "Runner": {
                    "RunContext": {
                      "AuthoringDebug": {
                        "UseConfiguredContext": true,
                        "SerialNumber": "OLD-DEBUG-SN",
                        "ProductCode": "OLD-DEBUG"
                      }
                    }
                  }
                }
                """);

            var options = RunnerContextOptionsLoader.Load(path).AuthoringDebug;
            var error = Assert.Throws<InvalidOperationException>(() => AuthoringDebugDutContext.Resolve(options));

            Assert.Contains("Context is required", error.Message);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void PublishedContext_DoesNotAddLegacyFlatRunParameters()
    {
        var snapshot = AuthoringDebugDutContext.Parse(ValidContext);
        var run = new TestPlanRun(new TestPlan(), Array.Empty<IResultListener>(), DateTime.UtcNow, 0, false);

        RunContextApplier.ApplyRunParameters(run, snapshot);

        Assert.Null(run.Parameters["LotNo", "CDPT"]);
        Assert.Null(run.Parameters["StationType", "CDPT"]);
        Assert.Null(run.Parameters["TesterId", "CDPT"]);
        Assert.Equal("DEBUG-SN", run.Parameters["SerialNumber", "CDPT"]);
        Assert.Equal("DEBUG", run.Parameters["ProductCode", "CDPT"]);
    }

    public static IEnumerable<object[]> InvalidContexts()
    {
        static string Mutate(Action<JsonObject> mutate)
        {
            var value = JsonNode.Parse(ValidContext)!.AsObject();
            mutate(value);
            return value.ToJsonString();
        }

        yield return new object[] { "blank", "  ", "Context is required" };
        yield return new object[] { "bad JSON", "{ nope", "invalid" };
        yield return new object[] { "array root", "[]", "JSON object" };
        yield return new object[] { "missing schema", Mutate(o => o.Remove("schemaVersion")), "schemaVersion" };
        yield return new object[] { "unsupported schema", Mutate(o => o["schemaVersion"] = "2.0"), "Unsupported schemaVersion" };
        yield return new object[] { "missing snapshot", Mutate(o => o.Remove("snapshotId")), "snapshotId" };
        yield return new object[] { "empty serial", Mutate(o => o["serialNumber"] = " "), "serialNumber" };
        yield return new object[] { "missing product", Mutate(o => o.Remove("productCode")), "productCode" };
        yield return new object[] { "missing source", Mutate(o => o.Remove("source")), "source" };
        yield return new object[] { "missing retrievedAt", Mutate(o => o.Remove("retrievedAt")), "retrievedAt" };
        yield return new object[] { "invalid retrievedAt", Mutate(o => o["retrievedAt"] = "not-a-date"), "retrievedAt" };
        yield return new object[] { "invalid revision", Mutate(o => o["upstreamRevision"] = 7), "upstreamRevision" };
        yield return new object[] { "missing attributes", Mutate(o => o.Remove("attributes")), "attributes" };
        yield return new object[] { "array attributes", Mutate(o => o["attributes"] = new JsonArray()), "attributes" };
        yield return new object[] { "string snapshotId", Mutate(o => o["snapshotId"] = 3), "snapshotId" };
    }

    [Theory]
    [MemberData(nameof(InvalidContexts))]
    public void InvalidEnabledContext_ReportsActionableError(string label, string json, string expected)
    {
        Assert.False(string.IsNullOrWhiteSpace(label));
        var error = Assert.Throws<InvalidOperationException>(() => AuthoringDebugDutContext.Parse(json));

        Assert.Contains("Authoring debug DUT context is invalid", error.Message, StringComparison.Ordinal);
        Assert.Contains(expected, error.Message, StringComparison.OrdinalIgnoreCase);
    }
}
