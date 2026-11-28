using Celbridge.Messaging;
using Celbridge.Platform;
using Celbridge.Projects;
using Celbridge.Settings;
using Celbridge.UserInterface;
using Celbridge.Utilities;
using Celbridge.WebHost;

namespace Celbridge.Tools;

/// <summary>
/// Workspace layout snapshot reported as part of app_get_state: the layout mode, whether the window fills the
/// screen or is maximized, and each workspace area token mapped to whether that area is currently on screen.
/// </summary>
public record class LayoutModeInfo(string Mode, bool IsFullScreen, bool IsMaximized, IReadOnlyDictionary<string, bool> AreaVisibility);

/// <summary>
/// A project package in the app_get_state package summary, with the package version its manifest declares.
/// </summary>
public record class ProjectPackageSummary(string Name, string PackageVersion);

/// <summary>
/// The Safe Mode state reported as part of app_get_state: whether the loaded workspace is in Safe Mode, and the name
/// of each cause. The causes are empty outside Safe Mode.
/// </summary>
public record class SafeModeInfo(bool IsActive, IReadOnlyList<string> Causes);

/// <summary>
/// Result returned by app_get_state, describing the current app and workspace state. DeveloperTools is true while
/// Developer Tools is available, so it is false while the setting is disabled or Safe Mode is on.
/// </summary>
public record class AppStateResult(
    string Version,
    string Configuration,
    bool IsLoaded,
    string ProjectName,
    SafeModeInfo SafeMode,
    IReadOnlyList<ProjectPackageSummary> Packages,
    int PackageLoadFailureCount,
    IReadOnlyDictionary<string, bool> FeatureFlags,
    bool DeveloperTools,
    string FocusedPanel,
    string ActiveUtility,
    LayoutModeInfo LayoutMode,
    IReadOnlyList<string> SpotlightLandmarks);

/// <summary>
/// Builds the AppStateResult snapshot describing current app and workspace state.
/// </summary>
public interface IAppStateProvider
{
    AppStateResult GetState();
}

internal sealed class AppStateProvider : IAppStateProvider
{
    // Every flag in FeatureFlagCatalog, so a new flag widens the get_state payload with no further wiring.
    private static readonly IReadOnlyList<FeatureFlagDescriptor> KnownFeatureFlags = ReadFeatureFlags();

    private readonly IAppEnvironment _environmentService;
    private readonly IProjectService _projectService;
    private readonly IWorkspaceWrapper _workspaceWrapper;
    private readonly IFeatureFlags _featureFlags;
    private readonly IWebViewService _webViewService;
    private readonly IFocusService _focusService;
    private readonly ILayoutService _layoutService;
    private readonly IWindowModeService _windowModeService;
    private readonly ISpotlightRegistry _spotlightRegistry;

    // The most recently broadcast active Utility Panel item, cached from ActiveUtilityChangedMessage so
    // app_get_state can report it without reading the UI panel off the tool thread. Reference assignment is
    // atomic, so the cross-thread read needs no lock.
    private string _activeUtilityId = string.Empty;

    public AppStateProvider(
        IAppEnvironment environmentService,
        IProjectService projectService,
        IWorkspaceWrapper workspaceWrapper,
        IFeatureFlags featureFlags,
        IWebViewService webViewService,
        IFocusService focusService,
        ILayoutService layoutService,
        IWindowModeService windowModeService,
        ISpotlightRegistry spotlightRegistry,
        IMessengerService messengerService)
    {
        _environmentService = environmentService;
        _projectService = projectService;
        _workspaceWrapper = workspaceWrapper;
        _featureFlags = featureFlags;
        _webViewService = webViewService;
        _focusService = focusService;
        _layoutService = layoutService;
        _windowModeService = windowModeService;
        _spotlightRegistry = spotlightRegistry;

        // This provider is a singleton, so the subscription lives for the app lifetime (no unregister needed).
        messengerService.Register<ActiveUtilityChangedMessage>(this, OnActiveUtilityChanged);
    }

    private void OnActiveUtilityChanged(object recipient, ActiveUtilityChangedMessage message)
    {
        _activeUtilityId = message.UtilityId;
    }

    public AppStateResult GetState()
    {
        var environmentInfo = _environmentService.GetEnvironmentInfo();

        var currentProject = _projectService.CurrentProject;
        var isLoaded = currentProject is not null;
        var projectName = currentProject?.ProjectName ?? "";

        // The summary filters and orders the registry's packages and failures the way app_list_packages does,
        // so the two report the same packages.
        var safeMode = new SafeModeInfo(false, Array.Empty<string>());
        var packages = new List<ProjectPackageSummary>();
        var packageLoadFailureCount = 0;
        if (_workspaceWrapper.IsWorkspaceLoaded)
        {
            var safeModeService = _workspaceWrapper.WorkspaceService.SafeModeService;
            var causes = safeModeService.Causes
                .Select(cause => cause.ToString())
                .ToList();
            safeMode = new SafeModeInfo(safeModeService.IsActive, causes);

            var packageService = _workspaceWrapper.WorkspaceService.PackageService;

            var projectPackages = packageService.GetAllPackages()
                .Where(package => package.Info.Origin == PackageOrigin.Project)
                .OrderBy(package => package.Info.Name, StringComparer.Ordinal);
            foreach (var package in projectPackages)
            {
                var packageVersion = package.Info.PackageVersion.ToString();
                packages.Add(new ProjectPackageSummary(package.Info.Name, packageVersion));
            }

            packageLoadFailureCount = packageService.GetLoadFailures()
                .Count(failure => failure.Origin == PackageOrigin.Project);
        }

        var featureFlags = new Dictionary<string, bool>(KnownFeatureFlags.Count);
        foreach (var flag in KnownFeatureFlags)
        {
            featureFlags[flag.Name] = _featureFlags.IsEnabled(flag);
        }

        var developerTools = _webViewService.GetDeveloperToolsAvailability() == DeveloperToolsAvailability.Enabled;

        var focusedPanel = _focusService.FocusedPanel.ToString();

        var activeUtility = isLoaded ? _activeUtilityId : string.Empty;

        var presentedAreas = _layoutService.PresentedAreas;
        var areaVisibility = new Dictionary<string, bool>();
        foreach (var area in WorkspaceAreaHelper.AllAreas)
        {
            areaVisibility[area.ToToken()] = presentedAreas.Contains(area);
        }

        var mode = _windowModeService.LayoutMode.ToString();
        var isFullScreen = _windowModeService.IsFullScreen;
        var isMaximized = _windowModeService.IsMaximized;
        var layoutMode = new LayoutModeInfo(mode, isFullScreen, isMaximized, areaVisibility);

        var spotlightLandmarks = _spotlightRegistry.GetLandmarks()
            .Select(landmark => landmark.Id)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToList();

        return new AppStateResult(
            Version: environmentInfo.AppVersion,
            Configuration: environmentInfo.Configuration,
            IsLoaded: isLoaded,
            ProjectName: projectName,
            SafeMode: safeMode,
            Packages: packages,
            PackageLoadFailureCount: packageLoadFailureCount,
            FeatureFlags: featureFlags,
            DeveloperTools: developerTools,
            FocusedPanel: focusedPanel,
            ActiveUtility: activeUtility,
            LayoutMode: layoutMode,
            SpotlightLandmarks: spotlightLandmarks);
    }

    private static IReadOnlyList<FeatureFlagDescriptor> ReadFeatureFlags()
    {
        var flags = FeatureFlagCatalog.Groups
            .SelectMany(group => group.Flags)
            .OrderBy(flag => flag.Name, StringComparer.Ordinal)
            .ToList();

        return flags;
    }
}
