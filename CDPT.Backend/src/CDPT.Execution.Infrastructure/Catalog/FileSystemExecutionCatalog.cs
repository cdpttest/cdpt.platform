using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using CDPT.Contracts.Execution;
using CDPT.Contracts.Settings;
using CDPT.Contracts.TapPlan;
using CDPT.Execution.Application.Abstractions;
using CDPT.Execution.Infrastructure.Options;
using CDPT.Runner.Adapter.Control;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CDPT.Execution.Infrastructure.Catalog;

/// <summary>
/// TapPlan catalog plus the OpenTAP Bench profile catalog. Bench profiles are read through
/// official InstrumentSettings/DutSettings/ConnectionSettings ComponentSettings, so the
/// backend and runner always use the same XML files.
/// </summary>
public sealed class FileSystemExecutionCatalog : IExecutionCatalog
{
    private static readonly Regex StepRegex = new(@"<TestStep\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex XmlProductCodeRegex = new(
        @"(?:ProductCodes?|产品编码)\s*[:=]\s*([^;\r\n<]+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly ExecutionPathsOptions _paths;
    private readonly RunnerSettingsClient _bench;
    private readonly ILogger<FileSystemExecutionCatalog> _logger;
    private readonly string _plansDirectory;
    private readonly TapPlanPathGuard _planPaths;
    private readonly Regex _productCodeRegex;

    public FileSystemExecutionCatalog(
        IOptions<ExecutionPathsOptions> options,
        RunnerSettingsClient bench,
        ILogger<FileSystemExecutionCatalog> logger)
    {
        _paths = options.Value;
        _bench = bench;
        _logger = logger;
        _planPaths = TapPlanPathGuard.Create(_paths.ResolveTapplanDirectory());
        _plansDirectory = _planPaths.RootPath;
        _productCodeRegex = new Regex(_paths.ProductCodePattern, RegexOptions.IgnoreCase | RegexOptions.Compiled);
    }

    public IReadOnlyList<PlanSummaryResponse> SearchPlans(string? productCode)
    {
        var query = productCode?.Trim() ?? string.Empty;
        var plans = LoadPlans();
        if (query.Length > 0)
        {
            plans = plans.Where(plan =>
            {
                if (_paths.RequireProductCodeInFileName)
                {
                    return plan.FileName.Contains(query, StringComparison.OrdinalIgnoreCase);
                }

                return plan.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || plan.FileName.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || plan.ProductCodes.Any(code => code.Contains(query, StringComparison.OrdinalIgnoreCase));
            }).ToArray();
        }

        return plans.OrderBy(plan => plan.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public PlanSummaryResponse? GetPlan(Guid planId) => LoadPlans().FirstOrDefault(plan => plan.PlanId == planId);

    public string? GetPlanPath(Guid planId)
    {
        var plan = GetPlan(planId);
        if (plan is null) return null;
        try
        {
            return _planPaths.ResolveExistingPath(plan.FileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _logger.LogWarning(ex, "TapPlan path is no longer confined to the configured Tapplan directory: {File}", plan.FileName);
            return null;
        }
    }

    public IReadOnlyList<ProfileSummaryResponse> ListProfiles()
    {
        var result = new List<ProfileSummaryResponse>();
        foreach (var profile in _bench.ListProfiles())
        {
            try
            {
                result.Add(ToSummary(_bench.GetProfile(profile.Name)));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Unable to read Bench profile {Profile}", profile.Name);
            }
        }

        return result;
    }

    public ProfileSummaryResponse? GetProfile(Guid profileId)
    {
        var name = _bench.ListProfiles().FirstOrDefault(profile => StableGuid("profile:" + profile.Name) == profileId)?.Name;
        return name == null ? null : ToSummary(_bench.GetProfile(name));
    }

    private ProfileSummaryResponse ToSummary(BenchProfileDto profile)
    {
        var resultListeners = new List<string>();
        try
        {
            var results = _bench.GetComponent("OpenTap.ResultSettings");
            resultListeners.AddRange(results.Items.Select(item => item.Name));
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "ResultSettings could not be read while listing profiles.");
        }

        var details = new ProfileDetailsResponse(
            profile.Instruments.Select(ToResource).ToArray(),
            profile.Duts.Select(ToResource).ToArray(),
            resultListeners,
            []);
        return new ProfileSummaryResponse(
            StableGuid("profile:" + profile.ProfileName),
            profile.ProfileName,
            "1.0",
            "OpenTAP Bench profile",
            "Production",
            details);
    }

    private static ProfileResourceInfo ToResource(SettingResourceDto resource) =>
        new(resource.Name, resource.TypeName, resource.Parameters
            .Where(parameter => parameter.TypeName != "resource")
            .ToDictionary(parameter => parameter.Name, parameter => parameter.Value, StringComparer.OrdinalIgnoreCase));

    private IReadOnlyList<PlanSummaryResponse> LoadPlans()
    {
        if (!Directory.Exists(_plansDirectory)) return [];

        var plans = new List<PlanSummaryResponse>();
        foreach (var file in Directory.EnumerateFiles(_plansDirectory, "*.TapPlan", SearchOption.TopDirectoryOnly))
        {
            if (!_planPaths.TryResolveExistingPath(file, out var safeFile))
            {
                _logger.LogWarning("Skipping TapPlan outside the configured Tapplan directory: {File}", file);
                continue;
            }

            try
            {
                var xml = File.ReadAllText(safeFile);
                var name = ReadPlanName(xml, safeFile);
                var codes = _productCodeRegex.Matches(Path.GetFileNameWithoutExtension(safeFile))
                    .Select(match => match.Value)
                    .Concat(XmlProductCodeRegex.Matches(xml)
                        .SelectMany(match => match.Groups[1].Value.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                plans.Add(new PlanSummaryResponse(
                    StableGuid("plan:" + Path.GetFullPath(safeFile)),
                    name,
                    "1.0",
                    Path.GetFileName(safeFile),
                    codes,
                    StepRegex.Matches(xml).Count));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Skipping unreadable TapPlan {File}", file);
            }
        }

        return plans;
    }

    private static string ReadPlanName(string xml, string file)
    {
        try
        {
            var document = XDocument.Parse(xml);
            var name = document.Root?.Attribute("Name")?.Value;
            if (!string.IsNullOrWhiteSpace(name)) return name;
        }
        catch
        {
            // Fall back to the filename for malformed plans.
        }

        return Path.GetFileNameWithoutExtension(file);
    }

    private static Guid StableGuid(string value) => new(System.Security.Cryptography.MD5.HashData(Encoding.UTF8.GetBytes(value)));
}
