using Celbridge.Commands;
using Celbridge.Dependencies;
using Celbridge.Dialog;
using Celbridge.FileSystem;
using Celbridge.Logging;
using Celbridge.Resources;
using Celbridge.Documents;
using Celbridge.Packages;
using Celbridge.Projects;
using Celbridge.Projects.Services;
using Celbridge.Utilities;
using Celbridge.Settings;
using Celbridge.UserInterface;
using Celbridge.UserInterface.Views.Controls;
using Celbridge.Workspace;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Localization;

namespace Celbridge.ProjectSettings.ViewModels;

/// <summary>
/// Coordinates the Project Settings editor: the section rail, the pending-changes state shared by every
/// section, the save tick that writes the draft to the project file, and the reload gesture. The running
/// workspace reflects a saved change only after a reload. Secrets are the exception. The Secrets section stores
/// each secret in the project secret store, outside the draft, and the change applies at once.
/// </summary>
public partial class ProjectSettingsEditorViewModel : ObservableObject
{
    // The stable key the Packages section is registered under, used to find its rail row when the
    // contribution issues change.
    private const string PackagesSectionKey = "Packages";

    /// <summary>
    /// The key of the Safe Mode section, which is shown only in Safe Mode.
    /// </summary>
    public const string SafeModeSectionKey = "SafeMode";

    private readonly ICommandService _commandService;
    private readonly ILogger<ProjectSettingsEditorViewModel> _logger;
    private readonly IStringLocalizer _stringLocalizer;
    private readonly ISettingsService _settings;
    private readonly ProjectSettingsContext _context;

    private readonly IProjectService _projectService;
    private readonly ILocalFileSystem _fileSystem;
    private readonly IResourceMonitor _resourceMonitor;

    private bool _loaded;

    // The text last written or last read, so an edit that lands back on it is not a change and a save
    // that would rewrite the same bytes is skipped.
    private string _savedConfigText = string.Empty;

    // The config the running workspace was built from, which the reconciled project file is compared
    // against to decide whether a reload would change anything.
    private string _loadedConfigText = string.Empty;

    // The loaded config instance the sections were last built against, used with the file content to skip
    // a rebuild when nothing changed.
    private ProjectConfig? _loadedConfig;

    // The working copy the sections edit, replaced each time the project file is read.
    private ProjectConfigDraft? _draft;

    // Section persistence is enabled only after the restore runs, so restoring the saved section does not
    // immediately rewrite it.
    private bool _sectionPersistenceEnabled;

    // The section to fall back on when the rail reports no selection.
    private SettingsSection? _lastSelectedSection;

    // True when the project file did not parse, so the sections have nothing to show and the editor
    // offers to open the file as text instead.
    [ObservableProperty]
    private bool _hasConfigError;

    [ObservableProperty]
    private string _configErrorDetail = string.Empty;

    /// <summary>
    /// True while the sections are the thing to show, which is whenever the config parsed.
    /// </summary>
    public bool HasSections => !HasConfigError;

    /// <summary>
    /// True when the load failure carried a message worth showing verbatim.
    /// </summary>
    public bool HasConfigErrorDetail => !string.IsNullOrWhiteSpace(ConfigErrorDetail);

    /// <summary>
    /// Returns true while the workspace is in Safe Mode. The error panel then says that most features are off.
    /// </summary>
    public bool IsSafeMode { get; }

    /// <summary>
    /// Returns true when the user has trusted the project. An untrusted project opens in Safe Mode.
    /// </summary>
    public bool IsTrusted { get; }

    /// <summary>
    /// Returns true when a dependency of a feature failed to install, which opened the project in Safe Mode.
    /// </summary>
    public bool HasDependencyInstallFailure { get; }

    /// <summary>
    /// Returns the Safe Mode section's text when a feature failed to install. The text names the feature, and points
    /// the user to the Features section. The text is empty when no feature failed to install.
    /// </summary>
    public string DependencyInstallFailureText { get; } = string.Empty;

    [ObservableProperty]
    private IReadOnlyList<SettingsSection> _sections = Array.Empty<SettingsSection>();

    [ObservableProperty]
    private SettingsSection? _selectedSection;

    public InformationSectionViewModel InformationSection { get; }
    public ResourcesSectionViewModel ResourcesSection { get; }
    public PackagesSectionViewModel PackagesSection { get; }
    public SecretsSectionViewModel SecretsSection { get; }
    public FileEditorsSectionViewModel FileEditorsSection { get; }
    public DocumentShortcutsSectionViewModel DocumentShortcutsSection { get; }
    public FeatureFlagsSectionViewModel FeatureFlagsSection { get; }

    public IRelayCommand ReloadProjectCommand { get; }

    public IRelayCommand TrustProjectCommand { get; }

    public IRelayCommand OpenInCodeEditorCommand { get; }

    private ResourceKey _fileResource;
    private IResourceKeySubscription? _fileSubscription;

    /// <summary>
    /// The project file this editor presents, set by the view when the document opens. The editor follows the
    /// changes to the file.
    /// </summary>
    public ResourceKey FileResource
    {
        get => _fileResource;
        set
        {
            _fileResource = value;
            FollowProjectFile();
        }
    }

    public ProjectSettingsEditorViewModel(
        ILogger<ProjectSettingsEditorViewModel> logger,
        IProjectService projectService,
        ICommandService commandService,
        IWorkspaceWrapper workspaceWrapper,
        ILocalFileSystem fileSystem,
        IStringLocalizer stringLocalizer,
        ISettingsService settingsService,
        IPackageLocalizationService packageLocalization,
        IFileTypeCatalog fileTypeCatalog,
        IIconService iconService,
        IDialogService dialogService,
        IProjectLoadReporter projectLoadReporter)
    {
        _logger = logger;
        _projectService = projectService;
        _commandService = commandService;
        _fileSystem = fileSystem;
        _resourceMonitor = workspaceWrapper.WorkspaceService.ResourceService.Monitor;
        _stringLocalizer = stringLocalizer;
        _settings = settingsService;

        ReloadProjectCommand = new AsyncRelayCommand(ReloadProjectAsync);
        TrustProjectCommand = new AsyncRelayCommand(TrustProjectAsync);
        OpenInCodeEditorCommand = new RelayCommand(OpenInCodeEditor);

        var project = projectService.CurrentProject;
        HasConfigError = project is not null && !project.ConfigIsHealthy;
        ConfigErrorDetail = project?.ConfigLoadFailure?.MessageChain ?? string.Empty;

        var safeModeService = workspaceWrapper.WorkspaceService.SafeModeService;
        IsSafeMode = safeModeService.IsActive;
        IsTrusted = !safeModeService.Causes.Contains(SafeModeCause.Untrusted);

        var dependencyInstallFailure = project?.DependencyInstallFailure;
        if (dependencyInstallFailure is not null)
        {
            HasDependencyInstallFailure = true;
            DependencyInstallFailureText = ComposeDependencyInstallFailureText(dependencyInstallFailure);
        }

        _context = new ProjectSettingsContext(workspaceWrapper, projectService, commandService, MarkPending);
        InformationSection = new InformationSectionViewModel(_context, projectLoadReporter);
        ResourcesSection = new ResourcesSectionViewModel(_context, dialogService);
        PackagesSection = new PackagesSectionViewModel(_context, packageLocalization);
        SecretsSection = new SecretsSectionViewModel(_context, packageLocalization);
        FileEditorsSection = new FileEditorsSectionViewModel(_context, fileTypeCatalog);
        DocumentShortcutsSection = new DocumentShortcutsSectionViewModel(_context, iconService, dialogService);
        FeatureFlagsSection = new FeatureFlagsSectionViewModel(_context, _stringLocalizer);

    }

    /// <summary>
    /// Drops the editor's subscriptions. Called when the document closes.
    /// </summary>
    public void Unregister()
    {
        _fileSubscription?.Dispose();
        _fileSubscription = null;
    }

    // Subscribes for the key before disposing the old subscription, so no change between the two is missed.
    private void FollowProjectFile()
    {
        var previousSubscription = _fileSubscription;
        _fileSubscription = null;

        if (!_fileResource.IsEmpty)
        {
            var handlers = new ResourceChangeHandlers(OnProjectFileChanges, OnProjectFileResync);
            var subscribeResult = _resourceMonitor.SubscribeToResources([_fileResource], handlers);
            if (subscribeResult.IsSuccess)
            {
                _fileSubscription = subscribeResult.Value;
            }
            else
            {
                _logger.LogWarning(subscribeResult, $"Failed to follow the changes to '{_fileResource}'");
            }
        }

        previousSubscription?.Dispose();
    }

    private void OnProjectFileChanges(ResourceChangeBatch batch)
    {
        if (batch.Changes.Any(change => change.State == ResourceItemState.File))
        {
            ReloadFromProjectFile();
        }
    }

    // The lost events may have included a write to the project file, so the file gets the same check as for a
    // change.
    private void OnProjectFileResync(ResourceResync resync)
    {
        ReloadFromProjectFile();
    }

    // An external write to the project file (a git checkout, or the Code Editor in a previous tab) wins,
    // the same way it does for every other document. A write this editor made is filtered by comparing
    // the file to what was last saved.
    private void ReloadFromProjectFile()
    {
        var project = _projectService.CurrentProject;
        if (project is null)
        {
            return;
        }

        // The resource monitor calls this on the UI thread, so the read crosses to the thread pool
        // rather than blocking it.
        var readResult = SyncRunner.Run(() => _fileSystem.ReadAllTextAsync(project.ProjectFilePath));
        if (readResult.IsFailure)
        {
            return;
        }

        var parseResult = ProjectConfigParser.ParseFromText(readResult.Value);
        if (parseResult.IsFailure)
        {
            return;
        }

        var configText = ProjectConfigSerializer.Serialize(parseResult.Value);
        if (string.Equals(configText, _savedConfigText, StringComparison.Ordinal))
        {
            return;
        }

        _draft = new ProjectConfigDraft(parseResult.Value);
        _context.Draft = _draft;
        _savedConfigText = configText;

        ReloadSections();
    }

    /// <summary>
    /// Supplies every section, in rail order, and selects the one to open at. The Safe Mode section is shown only in
    /// Safe Mode. In Safe Mode, that section comes first, and the editor opens at that section. Otherwise the editor
    /// opens at the section the user last had open. Called by the view, which is the only place that can build each
    /// section's content.
    /// </summary>
    public void InitializeSections(IReadOnlyList<SettingsSection> sections)
    {
        var safeModeSection = sections.FirstOrDefault(section => section.Key == SafeModeSectionKey);
        var shownSections = sections
            .Where(section => section.Key != SafeModeSectionKey)
            .ToList();
        if (IsSafeMode && safeModeSection is not null)
        {
            shownSections.Insert(0, safeModeSection);
        }

        Guard.IsTrue(shownSections.Count > 0);

        _sectionPersistenceEnabled = false;
        Sections = shownSections;

        if (IsSafeMode && safeModeSection is not null)
        {
            SelectedSection = safeModeSection;
        }
        else
        {
            // An unrecognized or empty key lands on the first section, which is what a new project gets.
            var storedKey = _settings.Get(SettingCatalog.Layout.ProjectSettingsSelectedSection);
            var storedSection = shownSections.FirstOrDefault(section => section.Key == storedKey);

            SelectedSection = storedSection ?? shownSections[0];
        }

        _sectionPersistenceEnabled = true;
    }

    /// <summary>
    /// Rebuilds every section from the project file. Skipped while the draft holds edits the save tick has
    /// not written yet, so the rebuild does not discard them.
    /// </summary>
    public void Refresh()
    {
        if (_loaded
            && HasUnsavedChanges)
        {
            return;
        }

        var fileConfig = ReadProjectFile();
        var loadedConfig = _context.GetLoadedConfig();

        // A rebuild resets the editor's view state (expander and scroll positions), so it is skipped when
        // neither the project file nor the loaded project has changed since the sections were built. The
        // loaded config instance changes only when a discovery pass runs.
        if (_loaded
            && ReferenceEquals(loadedConfig, _loadedConfig)
            && string.Equals(SerializeConfig(fileConfig), _savedConfigText, StringComparison.Ordinal))
        {
            return;
        }

        _loadedConfig = loadedConfig;
        _loadedConfigText = SerializeConfig(loadedConfig);

        if (fileConfig is not null)
        {
            LoadDraft(fileConfig);
        }

        InformationSection.Load();
        ResourcesSection.Load();
        PackagesSection.Load();
        SecretsSection.Load();
        FileEditorsSection.Load();
        DocumentShortcutsSection.Load();
        FeatureFlagsSection.Load();

        _loaded = true;

        UpdatePackagesSectionIssue();
        OnPropertyChanged(nameof(HasPendingChanges));
    }

    /// <summary>
    /// Whether the project file, reconciled against the loaded packages, differs from the config the running
    /// workspace was built from, so a reload would change something.
    /// </summary>
    public bool HasPendingChanges => _draft is not null
        && !string.Equals(SerializeConfig(_context.GetConfig()), _loadedConfigText, StringComparison.Ordinal);

    // Rebuilds every section from the draft that just replaced the previous one.
    private void ReloadSections()
    {
        InformationSection.Load();
        ResourcesSection.Load();
        PackagesSection.Load();
        SecretsSection.Load();
        FileEditorsSection.Load();
        DocumentShortcutsSection.Load();
        FeatureFlagsSection.Load();

        UpdatePackagesSectionIssue();
        OnPropertyChanged(nameof(HasPendingChanges));
    }

    partial void OnSelectedSectionChanged(SettingsSection? value)
    {
        if (value is null)
        {
            // Nothing in the rail clears the selection, but the property is public: hold the invariant that
            // a section is always showing rather than leaving it to callers.
            SelectedSection = _lastSelectedSection;
            return;
        }

        foreach (var section in Sections)
        {
            section.IsSelected = ReferenceEquals(section, value);
        }

        _lastSelectedSection = value;

        if (!_sectionPersistenceEnabled)
        {
            return;
        }

        // The Safe Mode section is gone after the next full load. So the stored section stays the one the user last
        // had open outside Safe Mode.
        if (value.Key == SafeModeSectionKey)
        {
            return;
        }

        if (!_settings.IsScopeAvailable(SettingScope.Workspace))
        {
            return;
        }

        // The key rather than the position, so inserting or reordering a section does not land a returning
        // user on a different one.
        _settings.Set(SettingCatalog.Layout.ProjectSettingsSelectedSection, value.Key);
    }

    // Flags the Packages row when any package has a configuration issue. The editor opens on Information,
    // so the issue is otherwise a section away from being seen.
    private void UpdatePackagesSectionIssue()
    {
        var hasIssues = PackagesSection.Packages.Any(package => package.HasIssues);

        foreach (var section in Sections)
        {
            if (section.Key == PackagesSectionKey)
            {
                section.HasIssue = hasIssues;
            }
        }
    }

    /// <summary>
    /// Whether the draft has moved away from what is on disk, so the save tick has something to write.
    /// </summary>
    public bool HasUnsavedChanges => _draft is not null
        && !string.Equals(_draft.Serialize(), _savedConfigText, StringComparison.Ordinal);

    /// <summary>
    /// Writes the draft to the project file. A no-op when the draft matches what is already there.
    /// </summary>
    public async Task<Result> SaveConfigAsync()
    {
        var draft = _draft;
        if (draft is null)
        {
            return Result.Ok();
        }

        var projectFilePath = _projectService.CurrentProject?.ProjectFilePath;
        if (string.IsNullOrEmpty(projectFilePath))
        {
            return Result.Ok();
        }

        var configText = draft.Serialize();
        if (string.Equals(configText, _savedConfigText, StringComparison.Ordinal))
        {
            return Result.Ok();
        }

        var writeResult = await _fileSystem.WriteAllTextAsync(projectFilePath, configText);
        if (writeResult.IsFailure)
        {
            return Result.Fail($"Failed to write the project config: '{projectFilePath}'")
                .WithErrors(writeResult);
        }

        _savedConfigText = configText;

        return Result.Ok();
    }

    // Reads and parses the project file. Null when there is no project or the file cannot be read or parsed.
    private ProjectConfig? ReadProjectFile()
    {
        var projectFilePath = _projectService.CurrentProject?.ProjectFilePath;
        if (string.IsNullOrEmpty(projectFilePath))
        {
            return null;
        }

        var parseResult = ProjectConfigParser.ParseFromFile(projectFilePath, _fileSystem);
        if (parseResult.IsFailure)
        {
            return null;
        }

        return parseResult.Value;
    }

    // Replaces the draft with the project file as parsed, without the defaults reconciling adds, so saving
    // writes back only what the file states.
    private void LoadDraft(ProjectConfig fileConfig)
    {
        _draft = new ProjectConfigDraft(fileConfig);
        _context.Draft = _draft;
        _savedConfigText = _draft.Serialize();
    }

    private static string SerializeConfig(ProjectConfig? config)
    {
        if (config is null)
        {
            return string.Empty;
        }

        return ProjectConfigSerializer.Serialize(config);
    }

    // Every section edit changes the draft, and the pending state is computed from it.
    private void MarkPending()
    {
        OnPropertyChanged(nameof(HasPendingChanges));
    }

    // Reloading rebuilds the workspace from the project file. The draft is saved first, because the save tick may not
    // have written the user's latest edits yet.
    private async Task ReloadProjectAsync()
    {
        var saveResult = await SaveConfigAsync();
        if (saveResult.IsFailure)
        {
            _logger.LogError(saveResult, "Failed to save the project config before reloading the project.");
            return;
        }

        _commandService.Execute<IReloadProjectCommand>();
    }

    // Trusting the project reloads it, and the reload rebuilds the workspace from the project file. The draft is saved
    // first, because the save tick may not have written the user's latest edits yet.
    private async Task TrustProjectAsync()
    {
        var saveResult = await SaveConfigAsync();
        if (saveResult.IsFailure)
        {
            _logger.LogError(saveResult, "Failed to save the project config before trusting the project.");
            return;
        }

        _commandService.Execute<ITrustProjectCommand>();
    }

    private string ComposeDependencyInstallFailureText(DependencyInstallFailure failure)
    {
        var featureTitle = _stringLocalizer.GetString(failure.Feature.TitleKey);

        return _stringLocalizer.GetString("ProjectSettings_SafeModeDependencyInstallFailed", featureTitle);
    }

    // Reopens the project file in the Code Editor, which is the only editor that can show a file the
    // config parser rejected.
    private void OpenInCodeEditor()
    {
        _commandService.Execute<IOpenDocumentCommand>(command =>
        {
            command.FileResource = FileResource;
            command.EditorId = DocumentConstants.CodeEditorId;
        });
    }
}
