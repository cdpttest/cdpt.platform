using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using CDPT.Contracts.Authoring;
using OpenTap;
using System.IO;

namespace CDPT.Runner.Host.Engine;

/// <summary>
/// Loads a TapPlan and recovers from unknown metadata or plugin elements reported by OpenTAP.
/// Only the elements named by the serializer error are removed from a temporary document;
/// valid test steps are left untouched.
/// </summary>
public static class PlanLoader
{
    private static readonly Regex UnknownElementRegex = new("Unable to read element '([^']+)'", RegexOptions.Compiled);
    private static readonly Regex MissingResourceRegex = new("Missing '([^']+)'", RegexOptions.Compiled);

    /// <summary>
    /// Loads a plan for the editor without letting a missing Bench resource block the UI.
    /// Missing resource elements are removed from a temporary XML stream and returned as issues.
    /// </summary>
    public static (TestPlan Plan, IReadOnlyList<AuthoringPlanIssue> Issues, IReadOnlyList<string> Warnings) LoadForEditing(string path)
    {
        var issues = new List<AuthoringPlanIssue>();
        var warnings = new List<string>();
        var document = XDocument.Load(path, LoadOptions.PreserveWhitespace);
        var removedAny = SanitizeSteps(document, warnings);
        var instrumentNames = ResourceNames(InstrumentSettings.Current);
        var dutNames = ResourceNames(DutSettings.Current);
        var connectionNames = ResourceNames(ConnectionSettings.Current);

        // Scan every resource element, not only direct TestStep children. Some plugins
        // serialize resource references inside nested parameter containers; those were
        // left behind and later caused OpenTAP PlanLoadException "Missing 'Sg'".
        foreach (var parameter in document.Descendants().ToArray())
        {
            if (string.Equals(parameter.Name.LocalName, "TestStep", StringComparison.OrdinalIgnoreCase)) continue;
            var source = parameter.Attribute("Source")?.Value;
            if (string.IsNullOrWhiteSpace(source)) continue;
            var candidate = parameter.Value.Trim();
            if (string.IsNullOrWhiteSpace(candidate)) continue;
            var names = source.Contains("InstrumentSettings", StringComparison.OrdinalIgnoreCase) ? instrumentNames
                : source.Contains("DutSettings", StringComparison.OrdinalIgnoreCase) ? dutNames
                : source.Contains("ConnectionSettings", StringComparison.OrdinalIgnoreCase) ? connectionNames
                : null;
            if (names == null || names.Contains(candidate)) continue;

            var step = parameter.Ancestors().FirstOrDefault(element =>
                string.Equals(element.Name.LocalName, "TestStep", StringComparison.OrdinalIgnoreCase));
            if (step == null || !Guid.TryParse(step.Attribute("Id")?.Value, out var stepId)) continue;

            issues.Add(new AuthoringPlanIssue(
                stepId,
                $"{parameter.Name.LocalName}: resource '{candidate}' does not exist in the selected Bench profile.",
                parameter.Name.LocalName));
            parameter.Remove();
            removedAny = true;
        }

        _ = removedAny;
        for (var attempt = 0; attempt < 12; attempt++)
        {
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(document.ToString(SaveOptions.DisableFormatting)));
            try
            {
                return (TestPlan.Load(stream, path, false), issues, warnings);
            }
            catch (Exception ex)
            {
                // Last-resort recovery for parameters that cannot be deserialized by the
                // installed DLL, or resources without a Source attribute. Remove only the
                // named elements and retry with the latest plugin metadata.
                var missingNames = MissingResourceRegex.Matches(ex.Message)
                    .Cast<Match>()
                    .Select(match => match.Groups[1].Value)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                var unknownNames = UnknownElementRegex.Matches(ex.Message)
                    .Cast<Match>()
                    .Select(match => match.Groups[1].Value)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                var names = missingNames.Concat(unknownNames).ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (names.Count == 0) throw;

                var removed = 0;
                foreach (var parameter in document.Descendants().ToArray())
                {
                    if (!names.Contains(parameter.Name.LocalName)) continue;
                    var step = parameter.Ancestors().FirstOrDefault(element =>
                        string.Equals(element.Name.LocalName, "TestStep", StringComparison.OrdinalIgnoreCase));
                    if (step == null)
                    {
                        // Unknown repository/tooling metadata can appear directly under TestPlan.
                        // It is not a Step parameter, but older .NET Framework serializers reject it.
                        if (parameter.Parent == document.Root)
                        {
                            parameter.Remove();
                            removed++;
                        }
                        continue;
                    }
                    if (!Guid.TryParse(step.Attribute("Id")?.Value, out var stepId)) continue;

                    var message = missingNames.Contains(parameter.Name.LocalName)
                        ? $"{parameter.Name.LocalName}: resource is missing from the selected Bench profile."
                        : $"{parameter.Name.LocalName}: parameter no longer exists in the loaded DLL; removed.";
                    if (missingNames.Contains(parameter.Name.LocalName))
                        issues.Add(new AuthoringPlanIssue(stepId, message, parameter.Name.LocalName));
                    else
                        warnings.Add($"Step '{GetStepName(step)}': {message}");
                    parameter.Remove();
                    removed++;
                }

                if (removed == 0) throw;
            }
        }

        throw new InvalidOperationException($"Test plan '{path}' still contains unresolved plugin data after cleanup.");
    }

    private static bool SanitizeSteps(XDocument document, List<string> warnings)
    {
        var changed = false;
        foreach (var step in document.Descendants()
                     .Where(element => string.Equals(element.Name.LocalName, "TestStep", StringComparison.OrdinalIgnoreCase))
                     .ToArray())
        {
            if (step.Document == null) continue;
            var typeName = step.Attribute("type")?.Value;
            var type = string.IsNullOrWhiteSpace(typeName) ? null : PluginManager.LocateType(typeName) ?? Type.GetType(typeName);
            if (type == null || !typeof(ITestStep).IsAssignableFrom(type))
            {
                warnings.Add($"Step '{GetStepName(step)}' omitted: test step type '{typeName ?? "(missing)"}' is not installed.");
                step.Remove();
                changed = true;
                continue;
            }

            var validProperties = type.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
                .Select(property => property.Name)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var parameter in step.Elements().ToArray())
            {
                if (string.Equals(parameter.Name.LocalName, "ChildTestSteps", StringComparison.OrdinalIgnoreCase)) continue;
                if (validProperties.Contains(parameter.Name.LocalName)) continue;
                // BreakCondition is an OpenTAP attached property serialized as
                // <BreakConditions>, so it is not present in the type's public properties.
                if (string.Equals(parameter.Name.LocalName, "BreakConditions", StringComparison.OrdinalIgnoreCase)
                    && typeof(ITestStepParent).IsAssignableFrom(type)) continue;
                // InputOutputRelationSerializer stores the Assign Output relations in an
                // attached property; it is not exposed as a CLR property on the step type.
                if (string.Equals(parameter.Name.LocalName, "TestStep.Inputs", StringComparison.OrdinalIgnoreCase)
                    && typeof(ITestStep).IsAssignableFrom(type)) continue;

                warnings.Add($"Step '{GetStepName(step)}': parameter '{parameter.Name.LocalName}' no longer exists in the loaded DLL; removed.");
                parameter.Remove();
                changed = true;
            }
        }

        return changed;
    }

    private static string GetStepName(XElement step) =>
        step.Elements().FirstOrDefault(element => string.Equals(element.Name.LocalName, "Name", StringComparison.OrdinalIgnoreCase))?.Value
        ?? step.Attribute("type")?.Value
        ?? "(unnamed step)";

    private static HashSet<string> ResourceNames(System.Collections.IEnumerable resources)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var resource in resources)
            {
                if (resource is IResource item) names.Add(item.Name);
                else if (resource is Connection connection) names.Add(connection.Name);
            }
        }
        catch
        {
            // Missing or partially loaded Bench settings simply produce no known names.
        }
        return names;
    }

    public static TestPlan Load(string path, bool cacheXml = false)
    {
        try
        {
            return TestPlan.Load(path, cacheXml: cacheXml);
        }
        catch (Exception firstError)
        {
            var document = XDocument.Load(path, LoadOptions.PreserveWhitespace);
            if (document.Root == null) throw;
            var message = firstError.Message;

            for (var attempt = 0; attempt < 10; attempt++)
            {
                var names = UnknownElementRegex.Matches(message)
                    .Cast<Match>()
                    .Select(m => m.Groups[1].Value)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();

                if (names.Length == 0) throw;

                var removed = 0;
                foreach (var name in names)
                {
                    var elements = document.Root.Elements()
                        .Where(e => string.Equals(e.Name.LocalName, name, StringComparison.OrdinalIgnoreCase))
                        .ToArray();
                    foreach (var element in elements)
                    {
                        element.Remove();
                        removed++;
                    }
                }

                if (removed == 0) throw;

                var sanitizedPath = Path.Combine(Path.GetTempPath(), $"cdpt-plan-{Guid.NewGuid():N}.TapPlan");
                document.Save(sanitizedPath);
                try
                {
                    return TestPlan.Load(sanitizedPath, cacheXml: cacheXml);
                }
                catch (Exception retryError)
                {
                    message = retryError.Message;
                }
                finally
                {
                    try { File.Delete(sanitizedPath); } catch { /* best effort */ }
                }
            }

            throw new InvalidOperationException($"Test plan '{path}' could not be loaded after removing unknown metadata elements.", firstError);
        }
    }
}
