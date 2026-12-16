using Celbridge.Dialog;
using Celbridge.Projects;
using Celbridge.Settings;
using System.ComponentModel;

namespace Celbridge.UserInterface.ViewModels;

public partial class NewProjectDialogViewModel : ObservableObject
{
    private const int ValidationDebounceMilliseconds = 200;

    private readonly ISettingsService _settingsService;
    private readonly IProjectService _projectService;
    private readonly IFilePickerService _filePickerService;
    private readonly IProjectTemplateService _templateService;
    private readonly ILocalFileSystem _fileSystem;

    private CancellationTokenSource? _validationCts;

    private bool _isFolderPickerOpen;

    [ObservableProperty]
    private bool _isCreateButtonEnabled;

    [ObservableProperty]
    private string _projectName = string.Empty;

    [ObservableProperty]
    private string _destFolderPath = string.Empty;

    // The path of the new project's folder. Empty while the name or the location is invalid.
    [ObservableProperty]
    private string _projectFolderPath = string.Empty;

    // ProjectFolderPath in two parts, so the dialog can shorten the location and still show the folder's name.
    [ObservableProperty]
    private string _previewLocation = string.Empty;

    [ObservableProperty]
    private string _previewFolderName = string.Empty;

    [ObservableProperty]
    private string _validationErrorMessage = string.Empty;

    [ObservableProperty]
    private bool _isValidationErrorVisible = false;

    [ObservableProperty]
    private IReadOnlyList<ProjectTemplate> _templates = [];

    [ObservableProperty]
    private ProjectTemplate? _selectedTemplate;

    public NewProjectConfig? NewProjectConfig { get; private set; }

    public NewProjectDialogViewModel(
        ISettingsService settingsService,
        IProjectService projectService,
        IFilePickerService filePickerService,
        IProjectTemplateService templateService,
        ILocalFileSystem fileSystem)
    {
        _settingsService = settingsService;
        _projectService = projectService;
        _filePickerService = filePickerService;
        _templateService = templateService;
        _fileSystem = fileSystem;

        // Initialize templates
        _templates = _templateService.GetTemplates();

        // Try to restore the previously selected template
        var previousTemplateName = _settingsService.Get(SettingCatalog.Project.PreviousNewProjectTemplateName);
        if (!string.IsNullOrEmpty(previousTemplateName))
        {
            _selectedTemplate = _templates.FirstOrDefault(t => t.Name == previousTemplateName);
        }

        // Fall back to default template if persisted template doesn't exist
        _selectedTemplate ??= _templateService.GetDefaultTemplate();

        PropertyChanged += NewProjectDialogViewModel_PropertyChanged;
    }

    // Resolves the default destination folder and runs the first validation pass.
    // The dialog calls this before it is shown so the folder probes go through the
    // async gateway instead of blocking the constructor on a stat.
    public async Task InitializeAsync()
    {
        // Default folder fallback chain:
        // 1. Previous project folder, if it exists.
        // 2. The user's Documents folder, if it exists.
        // 3. The previous path as-is, which may be invalid (validation disables Create).
        var previousFolder = _settingsService.Get(SettingCatalog.Project.PreviousNewProjectFolderPath);
        if (!string.IsNullOrEmpty(previousFolder)
            && await _fileSystem.GetKindAsync(previousFolder) == StorageItemKind.Folder)
        {
            DestFolderPath = previousFolder;
            return;
        }

        var documentsFolder = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (await _fileSystem.GetKindAsync(documentsFolder) == StorageItemKind.Folder)
        {
            DestFolderPath = documentsFolder;
            return;
        }

        DestFolderPath = previousFolder ?? string.Empty;
    }

    private void NewProjectDialogViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DestFolderPath) && Path.Exists(DestFolderPath))
        {
            // Remember the newly selected destination folder
            var trimmedPath = DestFolderPath.TrimEnd('/').TrimEnd('\\');
            _settingsService.Set(SettingCatalog.Project.PreviousNewProjectFolderPath, trimmedPath);
        }

        if (e.PropertyName == nameof(DestFolderPath)
            || e.PropertyName == nameof(ProjectName))
        {
            ScheduleValidation();
        }

        if (e.PropertyName == nameof(ProjectFolderPath))
        {
            // Keep the separator with the folder's name, so it still shows when the location is shortened.
            char[] separators = [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar];
            var nameStart = Math.Max(0, ProjectFolderPath.LastIndexOfAny(separators));
            PreviewLocation = ProjectFolderPath[..nameStart];
            PreviewFolderName = ProjectFolderPath[nameStart..];
        }
    }

    // AllowConcurrentExecutions keeps the button enabled while the folder picker is open. A disabled button loses
    // keyboard focus, and focus would then be on another control when the picker closes.
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task SelectFolderAsync()
    {
        if (_isFolderPickerOpen)
        {
            return;
        }

        _isFolderPickerOpen = true;
        try
        {
            var pickResult = await _filePickerService.PickSingleFolderAsync();
            if (pickResult.IsSuccess)
            {
                var folder = pickResult.Value;
                if (await _fileSystem.GetKindAsync(folder) == StorageItemKind.Folder)
                {
                    DestFolderPath = folder;
                }
            }
        }
        finally
        {
            _isFolderPickerOpen = false;
        }
    }

    private void ScheduleValidation()
    {
        // Cancel the previous pass and open a fresh debounce window. The old token
        // source is left for the garbage collector rather than disposed, because
        // its in-flight ValidateAsync may still hold the token.
        _validationCts?.Cancel();
        _validationCts = new CancellationTokenSource();
        _ = ValidateAsync(_validationCts.Token);
    }

    // Debounced, latest-wins validation. A newer change cancels the prior token,
    // so a superseded pass bails at the delay or before applying its result.
    // Continuations resume on the UI thread, so compute-then-apply is effectively
    // atomic and the newest pass wins.
    private async Task ValidateAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(ValidationDebounceMilliseconds, cancellationToken);

            var outcome = await ComputeValidationAsync();
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            ApplyValidationOutcome(outcome);
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer change; discard this pass.
        }
    }

    private async Task<ValidationOutcome> ComputeValidationAsync()
    {
        // Trim the name, because Windows removes trailing spaces when it creates a folder. Otherwise the project's
        // path wouldn't match the folder on disk.
        var projectName = ProjectName.Trim();
        if (!ResourceKey.IsValidSegment(projectName))
        {
            return ValidationOutcome.Invalid("NewProjectDialog_InvalidProjectName");
        }

        if (await _fileSystem.GetKindAsync(DestFolderPath) != StorageItemKind.Folder)
        {
            return ValidationOutcome.Invalid("NewProjectDialog_InvalidFolderPath");
        }

        var projectFolderPath = Path.Combine(DestFolderPath, projectName);
        if (await _fileSystem.GetKindAsync(projectFolderPath) == StorageItemKind.Folder)
        {
            return ValidationOutcome.Invalid("NewProjectDialog_FolderAlreadyExists");
        }

        return ValidationOutcome.Valid(projectFolderPath);
    }

    private void ApplyValidationOutcome(ValidationOutcome outcome)
    {
        IsCreateButtonEnabled = outcome.CanCreate;
        ProjectFolderPath = outcome.ProjectFolderPath;
        ValidationErrorMessage = outcome.ErrorMessageKey;

        // The error stays hidden until the user has typed a name, so an empty
        // dialog does not open showing a validation error.
        IsValidationErrorVisible = !outcome.CanCreate
            && !string.IsNullOrEmpty(ProjectName);
    }

    // Outcome of one validation pass: whether Create is allowed, the new
    // project's folder (empty when invalid), and the localization key for the
    // error message (empty when valid).
    private sealed record ValidationOutcome(
        bool CanCreate,
        string ProjectFolderPath,
        string ErrorMessageKey)
    {
        public static ValidationOutcome Valid(string projectFolderPath) =>
            new(true, projectFolderPath, string.Empty);

        public static ValidationOutcome Invalid(string errorMessageKey) =>
            new(false, string.Empty, errorMessageKey);
    }

    [RelayCommand]
    private void CreateProject()
    {
        if (SelectedTemplate is null)
        {
            return;
        }

        var projectFilePath = Path.Combine(ProjectFolderPath, ProjectConstants.ProjectFileName);
        var config = new NewProjectConfig(projectFilePath, SelectedTemplate);
        if (_projectService.ValidateNewProjectConfig(config).IsSuccess)
        {
            // If the config is not valid then NewProjectConfig will remain null
            NewProjectConfig = config;

            // Persist the template selection only when project is successfully created
            _settingsService.Set(SettingCatalog.Project.PreviousNewProjectTemplateName, SelectedTemplate.Name);
        }

        // The dialog closes automatically after the Create button is clicked.
    }
}

