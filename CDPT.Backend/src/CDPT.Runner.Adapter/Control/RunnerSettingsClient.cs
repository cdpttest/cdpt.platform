using CDPT.Contracts.Settings;
using CDPT.Contracts.Execution;

namespace CDPT.Runner.Adapter.Control;

/// <summary>
/// Typed settings facade over a runner control process. The API layer only sees
/// these DTOs; no engine assembly is loaded in the API process.
/// </summary>
public sealed class RunnerSettingsClient : IDisposable
{
    private readonly RunnerControlClientOptions _options;
    private readonly object _sync = new();
    private RunnerControlClient? _client;

    public RunnerSettingsClient(RunnerControlClientOptions options) => _options = options;

    private RunnerControlClient Client
    {
        get
        {
            lock (_sync)
            {
                if (_client is { } existing) return existing;
                _client = RunnerControlClient.StartAsync(_options, TimeSpan.FromSeconds(60)).GetAwaiter().GetResult();
                return _client;
            }
        }
    }

    public SettingsOverviewDto Overview() => Client.Invoke<SettingsOverviewDto>(RunnerControlCommands.SettingsOverview)!;
    public IReadOnlyList<BenchProfileSummaryDto> ListProfiles() => Client.Invoke<BenchProfileSummaryDto[]>(RunnerControlCommands.SettingsProfiles) ?? [];
    public BenchProfileDto GetProfile(string profileName) => Client.Invoke<BenchProfileDto>(RunnerControlCommands.SettingsProfile, new { name = profileName })!;
    public BenchProfileDto SaveProfile(string profileName, SaveBenchProfileRequest request) => Client.Invoke<BenchProfileDto>(RunnerControlCommands.SettingsSaveProfile, new { name = profileName, request })!;
    public BenchProfileDto CreateProfile(string profileName) => Client.Invoke<BenchProfileDto>(RunnerControlCommands.SettingsCreateProfile, new { name = profileName })!;
    public void DeleteProfile(string profileName) => Client.Invoke<object>(RunnerControlCommands.SettingsDeleteProfile, new { name = profileName });
    public void SelectProfile(string profileName) => Client.Invoke<object>(RunnerControlCommands.SettingsSelectProfile, new { name = profileName });
    public string CurrentProfile() => Client.Invoke<string>(RunnerControlCommands.SettingsCurrentProfile) ?? "Default";
    public IReadOnlyList<ComponentSettingSummaryDto> ListComponents() => Client.Invoke<ComponentSettingSummaryDto[]>(RunnerControlCommands.SettingsComponents) ?? [];
    public IReadOnlyList<ComponentSettingSummaryDto> ListAvailableComponents() => Client.Invoke<ComponentSettingSummaryDto[]>(RunnerControlCommands.SettingsAvailableComponents) ?? [];
    public ComponentSettingDto GetComponent(string typeName) => Client.Invoke<ComponentSettingDto>(RunnerControlCommands.SettingsComponent, new { typeName })!;
    public ComponentSettingDto CreateComponent(string typeName) => Client.Invoke<ComponentSettingDto>(RunnerControlCommands.SettingsCreateComponent, new { typeName })!;
    public ComponentSettingDto SaveComponent(string typeName, SaveComponentSettingRequest request) => Client.Invoke<ComponentSettingDto>(RunnerControlCommands.SettingsSaveComponent, new { typeName, request })!;
    public IReadOnlyList<SettingPluginTypeDto> ListResourceTypes(string kind) => Client.Invoke<SettingPluginTypeDto[]>(RunnerControlCommands.SettingsResourceTypes, new { kind }) ?? [];
    public ResultDisplayDefaultsDto ResultDisplayDefaults() => Client.Invoke<ResultDisplayDefaultsDto>(RunnerControlCommands.SettingsResultDisplay) ?? new ResultDisplayDefaultsDto("standard-measurement", []);

    public void Dispose()
    {
        lock (_sync)
        {
            _client?.Dispose();
            _client = null;
        }
    }
}
