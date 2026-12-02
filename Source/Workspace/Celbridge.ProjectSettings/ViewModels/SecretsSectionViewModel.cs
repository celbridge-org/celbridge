using System.Collections.ObjectModel;
using Celbridge.Packages;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Celbridge.ProjectSettings.ViewModels;

/// <summary>
/// Drives the Secrets section: a group for each loaded package that declares a secret, with a field for each
/// declared secret. A package that the project turns off still gets a group. Each field stores the field's value in
/// the project secret store at once, so a change needs no reload.
/// </summary>
public partial class SecretsSectionViewModel : ProjectSettingsSectionViewModel
{
    private readonly IPackageLocalizationService _packageLocalization;

    public ObservableCollection<SecretGroupViewModel> Groups { get; } = new();

    /// <summary>
    /// True when a package declares a secret and this computer has no secure store. The section then shows a notice
    /// in place of the groups.
    /// </summary>
    [ObservableProperty]
    private bool _isStoreNoticeVisible;

    public override string EmptyText => ProjectSettingsLabels.SecretsEmpty;

    public string StoreNoticeText => ProjectSettingsLabels.SecretsUnavailable;

    public SecretsSectionViewModel(ProjectSettingsContext context, IPackageLocalizationService packageLocalization)
        : base(context)
    {
        _packageLocalization = packageLocalization;
    }

    public override void Load()
    {
        Groups.Clear();
        IsStoreNoticeVisible = false;

        var packageService = WorkspaceService?.PackageService;
        var secretStore = WorkspaceService?.ProjectSecretStore;
        if (packageService is null
            || secretStore is null)
        {
            SetNotLoadedContentState();
            return;
        }

        var packages = packageService.GetAllPackages()
            .Where(package => package.Info.SecretDeclarations.Count > 0)
            .ToList();

        // The notice takes the place of the groups. A project without declared secrets shows the empty message
        // instead.
        if (packages.Count > 0
            && !secretStore.IsAvailable)
        {
            IsStoreNoticeVisible = true;
            SetNotLoadedContentState();
            return;
        }

        foreach (var package in packages)
        {
            Groups.Add(BuildGroup(package.Info, secretStore));
        }

        SetLoadedContentState(Groups.Count);
    }

    private SecretGroupViewModel BuildGroup(PackageInfo package, IProjectSecretStore secretStore)
    {
        var packageStrings = _packageLocalization.LoadStrings(package);

        var secrets = new List<SecretItemViewModel>();
        foreach (var declaration in package.SecretDeclarations)
        {
            var secretId = new SecretId(package.Name, declaration.Key);
            var item = new SecretItemViewModel(
                $"project-settings-secret:{package.Name}:{declaration.Key}",
                packageStrings.Resolve(declaration.DisplayName),
                packageStrings.Resolve(declaration.Description),
                new ProjectSecretSlot(secretStore, secretId));

            secrets.Add(item);
        }

        var title = ProjectSettingsLabels.PackageTitle(packageStrings, package);

        return new SecretGroupViewModel(title, secrets);
    }
}
