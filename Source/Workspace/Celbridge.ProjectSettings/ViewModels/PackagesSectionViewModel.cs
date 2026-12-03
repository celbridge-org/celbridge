using System.Collections.ObjectModel;
using Celbridge.Commands;
using Celbridge.Core;
using Celbridge.Documents;
using Celbridge.Logging;
using Celbridge.Packages;
using Celbridge.Projects;
using Celbridge.UserInterface.Helpers;

namespace Celbridge.ProjectSettings.ViewModels;

/// <summary>
/// Drives the Packages section: every user-curatable package with its contributions nested beneath, each
/// with an enable checkbox and descriptor form fields.
/// </summary>
public class PackagesSectionViewModel : ProjectSettingsSectionViewModel
{
    private readonly IPackageLocalizationService _packageLocalization;
    private readonly ILogger<PackagesSectionViewModel> _logger;

    public ObservableCollection<PackageItemViewModel> Packages { get; } = new();

    public PackagesSectionViewModel(ProjectSettingsContext context, IPackageLocalizationService packageLocalization)
        : base(context)
    {
        _packageLocalization = packageLocalization;
        _logger = ServiceLocator.AcquireService<ILogger<PackagesSectionViewModel>>();
    }

    public override void Load()
    {
        Packages.Clear();

        var config = GetConfig();
        var packageService = WorkspaceService?.PackageService;
        if (config is null
            || packageService is null)
        {
            return;
        }

        var allPackages = packageService.GetAllPackages();

        var issuesByEditorId = packageService.GetContributionIssues()
            .GroupBy(issue => issue.EditorId)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<ContributionIssue>)group.ToArray());

        BuildPackages(config, allPackages, issuesByEditorId);
    }

    // Each non-disabled, user-curatable package becomes a row with its contributions nested beneath it.
    // A recommended contribution starts enabled, an optional one starts disabled, and a required one shows
    // no checkbox. Overrides from the normalized config supply the checkbox state and any non-default config
    // values.
    private void BuildPackages(
        ProjectConfig config,
        IReadOnlyList<Package> allPackages,
        IReadOnlyDictionary<string, IReadOnlyList<ContributionIssue>> issuesByEditorId)
    {
        var disabledPackages = new HashSet<string>(config.Packages.Disabled, StringComparer.Ordinal);

        var overridesByRef = new Dictionary<(string Package, string Contribution), ContributionOverride>();
        foreach (var contributionOverride in config.ContributionOverrides)
        {
            overridesByRef[(contributionOverride.PackageName, contributionOverride.ContributionId)] = contributionOverride;
        }

        foreach (var package in allPackages)
        {
            var name = package.Info.Name;

            // Always-active packages are built-in infrastructure and are not user-curatable.
            if (Celbridge.Packages.BuiltInEditors.IsAlwaysActivePackage(name))
            {
                continue;
            }

            var isEnabled = !disabledPackages.Contains(name);

            // The package's title and its contributions all resolve against the package's strings, so the strings
            // load once per package.
            var packageStrings = _packageLocalization.LoadStrings(package.Info);

            ResourceKey? manifestResource = null;
            string? version = null;
            if (package.Info.Origin == PackageOrigin.Project)
            {
                var manifestPath = System.IO.Path.Combine(package.Info.PackageFolder, PackageConstants.ManifestFileName);
                manifestResource = ResolveManifestResource(manifestPath);

                // A package at the default version shows none, so a version that differs from it stands out.
                // Bundled manifests declare no version.
                if (package.Info.PackageVersion != SemanticVersion.Default)
                {
                    version = package.Info.PackageVersion.ToString();
                }
            }

            var packageInfo = new PackageItemInfo
            {
                Name = name,
                NameLabel = PackageNameLabel(package),
                DisplayName = ProjectSettingsLabels.PackageTitle(packageStrings, package.Info),
                ManifestResource = manifestResource,
                Version = version,
            };

            var packageItem = new PackageItemViewModel(packageInfo, isEnabled, SetPackageDisabled, OpenManifest, RevealManifest);

            foreach (var contribution in package.Editors)
            {
                overridesByRef.TryGetValue((name, contribution.Id), out var contributionOverride);

                var contributionEnabled = contribution.Activation == ActivationPolicy.Optional
                    ? contributionOverride?.Enabled ?? false
                    : !(contributionOverride?.Disabled ?? false);

                var row = BuildContributionRow(contribution, packageStrings, contributionOverride, contributionEnabled, issuesByEditorId);
                packageItem.Contributions.Add(row);
            }

            Packages.Add(packageItem);
        }
    }

    private ContributionItemViewModel BuildContributionRow(
        EditorContribution contribution,
        IPackageStrings packageStrings,
        ContributionOverride? contributionOverride,
        bool isEnabled,
        IReadOnlyDictionary<string, IReadOnlyList<ContributionIssue>> issuesByEditorId)
    {
        var packageName = contribution.Package.Name;
        var displayName = ContributionDisplayName(contribution, packageStrings);
        var fileExtensions = contribution.FileTypes
            .Select(fileType => fileType.FileExtension.ToLowerInvariant())
            .ToArray();
        var editorId = EditorId.Create(packageName, contribution.Id).ToString();
        var iconName = contribution.UtilityDescriptor?.Icon ?? string.Empty;

        issuesByEditorId.TryGetValue(editorId, out var issues);

        var description = string.Empty;
        if (!string.IsNullOrWhiteSpace(contribution.Description))
        {
            description = packageStrings.Resolve(contribution.Description);
        }

        ResourceKey? manifestResource = null;
        if (contribution.Package.Origin == PackageOrigin.Project)
        {
            manifestResource = ResolveManifestResource(contribution.ManifestPath);
        }

        var info = new ContributionItemInfo
        {
            PackageName = packageName,
            ContributionId = contribution.Id,
            DisplayName = displayName,
            Description = description,
            IsUtility = contribution.IsUtility,
            IconName = iconName,
            ManifestResource = manifestResource,
            IsOptional = contribution.Activation == ActivationPolicy.Optional,
            CanToggle = contribution.Activation != ActivationPolicy.Required,
            EditorId = editorId,
            FileExtensions = fileExtensions,
            Issues = issues ?? []
        };

        var row = new ContributionItemViewModel(info, SetContributionEnabled, OpenManifest, RevealManifest);

        foreach (var descriptor in contribution.ConfigDescriptors)
        {
            var fieldInfo = new ConfigFieldInfo
            {
                Descriptor = descriptor,
                PackageName = packageName,
                ContributionId = contribution.Id,
                DisplayName = packageStrings.Resolve(descriptor.DisplayName),
                Description = packageStrings.Resolve(descriptor.Description)
            };

            object? rawValue = null;
            contributionOverride?.Config.TryGetValue(descriptor.Key, out rawValue);
            var field = new ConfigFieldViewModel(fieldInfo, rawValue, CommitContributionValue);
            row.ConfigFields.Add(field);
        }

        row.InitializeState(isEnabled);

        return row;
    }

    // Resolves a project manifest's absolute path to its resource key, or null when the path is not under
    // any registered root. Only project manifests are resolved; a bundled package's manifest lives in the
    // application folder and has no resource key, so it is never openable.
    private ResourceKey? ResolveManifestResource(string manifestPath)
    {
        var rootHandlerRegistry = WorkspaceService?.ResourceService.RootHandlers;
        if (rootHandlerRegistry is null)
        {
            return null;
        }

        var getKeyResult = rootHandlerRegistry.GetResourceKey(manifestPath);
        if (getKeyResult.IsFailure)
        {
            _logger.LogWarning(getKeyResult, $"Failed to resolve manifest resource: {manifestPath}");
            return null;
        }

        return getKeyResult.Value;
    }

    private void SetPackageDisabled(string packageName, bool disabled)
    {
        EditConfig(draft => draft.SetPackageDisabled(packageName, disabled));
    }

    private void SetContributionEnabled(ContributionItemViewModel row, bool enabled)
    {
        if (row.IsOptional)
        {
            EditConfig(draft => draft.SetContributionEnabled(row.PackageName, row.ContributionId, enabled));
            return;
        }

        EditConfig(draft => draft.SetContributionDisabled(row.PackageName, row.ContributionId, !enabled));
    }

    private void CommitContributionValue(string packageName, string contributionId, string key, ConfigEditValue? value)
    {
        if (value is null)
        {
            EditConfig(draft => draft.RemoveContributionValue(packageName, contributionId, key));
            return;
        }

        EditConfig(draft => draft.SetContributionValue(packageName, contributionId, key, value));
    }

    private string PackageNameLabel(Package package)
    {
        var name = package.Info.Name;
        if (package.Info.Origin == PackageOrigin.Bundled)
        {
            return ProjectSettingsLabels.BuiltInPackageName(name);
        }

        return name;
    }

    private static string ContributionDisplayName(EditorContribution contribution, IPackageStrings packageStrings)
    {
        var displayName = contribution.DisplayName;
        if (string.IsNullOrWhiteSpace(displayName))
        {
            return PackageDisplayText.Humanize(contribution.Id);
        }

        return packageStrings.Resolve(displayName);
    }
}
