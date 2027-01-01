using CDPT.Authoring.Infrastructure.Options;
using CDPT.Contracts.Authoring;
using CDPT.Contracts.TapPlan;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CDPT.Authoring.Infrastructure.Plans;

public sealed class AuthoringPlanStore
{
    private readonly string _directory;
    private readonly TapPlanPathGuard _paths;
    private readonly ILogger<AuthoringPlanStore> _logger;

    public AuthoringPlanStore(IOptions<AuthoringPathsOptions> options, ILogger<AuthoringPlanStore> logger)
    {
        _paths = TapPlanPathGuard.Create(options.Value.ResolveTapplanDirectory());
        _directory = _paths.RootPath;
        _logger = logger;
    }

    public IReadOnlyList<AuthoringPlanFile> List()
    {
        if (!Directory.Exists(_directory)) return [];
        return Directory.EnumerateFiles(_directory, "*.TapPlan", SearchOption.TopDirectoryOnly)
            .Where(file =>
            {
                if (_paths.TryResolveExistingPath(file, out _)) return true;
                _logger.LogWarning("Skipping TapPlan outside the configured Tapplan directory: {File}", file);
                return false;
            })
            .Select(safeFile =>
            {
                var info = new FileInfo(safeFile);
                return new AuthoringPlanFile(info.Name, Path.GetFileNameWithoutExtension(info.Name), info.FullName, info.Length, info.LastWriteTimeUtc);
            })
            .OrderBy(item => item.FileName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public string ResolvePath(string fileName)
    {
        return _paths.ResolvePath(fileName);
    }

    public string CreatePath(string fileName)
    {
        return _paths.ResolveNewPath(fileName);
    }

    public string ResolveExistingPath(string fileName)
    {
        return _paths.ResolveExistingPath(fileName);
    }

    public string ResolveSavePath(string fileName) => _paths.ResolveSavePath(fileName);

    public string ResolveSaveAsPath(string fileName, string currentPath) => _paths.ResolveSaveAsPath(fileName, currentPath);
}
