using CDPT.OpenTap;
using CDPT.Runner.Host.Engine;

namespace CDPT.Authoring.IntegrationTests;

[Collection("OpenTap serial")]
public sealed class PlanLoaderMetadataTests
{
    private static readonly bool OpenTapAvailable = InitializeOpenTap();

    [Fact]
    public void LoadForEditing_RecoversFromUnknownRootMetadata()
    {
        if (!OpenTapAvailable) return;

        var path = CreatePlanWithUnknownMetadata();
        try
        {
            var before = File.ReadAllText(path);
            var (plan, issues, warnings) = PlanLoader.LoadForEditing(path);

            Assert.Single(plan.Steps);
            Assert.Equal("Keep Me", plan.Steps[0].Name);
            Assert.Empty(issues);
            Assert.Empty(warnings);
            // Recovery happens on an in-memory copy; opening for editing must not rewrite
            // the operator's plan or its external tooling metadata.
            Assert.Equal(before, File.ReadAllText(path));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void Load_RecoversFromUnknownRootMetadata()
    {
        if (!OpenTapAvailable) return;

        var path = CreatePlanWithUnknownMetadata();
        try
        {
            var plan = PlanLoader.Load(path);

            Assert.Single(plan.Steps);
            Assert.Equal("Keep Me", plan.Steps[0].Name);
            Assert.Contains("ExternalToolVersion", File.ReadAllText(path));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private static string CreatePlanWithUnknownMetadata()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cdpt-plan-metadata-{Guid.NewGuid():N}.TapPlan");
        var stepId = Guid.NewGuid();
        var xml = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <TestPlan type="OpenTap.TestPlan">
              <Steps>
                <TestStep type="OpenTapTestDemo.BoolTest" Id="{stepId}">
                  <Name Metadata="Step Name">Keep Me</Name>
                </TestStep>
              </Steps>
              <ExternalToolVersion Metadata="Test Plan Version">1.0</ExternalToolVersion>
              <ExternalToolBranch>feature/unknown-metadata</ExternalToolBranch>
              <Package.Dependencies />
            </TestPlan>
            """;
        File.WriteAllText(path, xml);
        return path;
    }

    private static bool InitializeOpenTap()
    {
        var tapPath = Environment.GetEnvironmentVariable("TAP_PATH") ?? @"C:\OpenTap";
        if (!File.Exists(Path.Combine(tapPath, "OpenTap.dll"))) return false;
        OpenTapEnvironment.Configure(tapPath, scanPlugins: true);
        return true;
    }
}
