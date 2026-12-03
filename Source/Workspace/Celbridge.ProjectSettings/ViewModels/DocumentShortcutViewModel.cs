using Celbridge.Projects;
using Celbridge.UserInterface;
using Celbridge.UserInterface.Helpers;
using Celbridge.Workspace;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Celbridge.ProjectSettings.ViewModels;

/// <summary>
/// One document shortcut as its settings card presents it: the resource it opens as a document, where it
/// opens, whether it opens when the project loads, and its optional Utility Rail button.
/// </summary>
public partial class DocumentShortcutViewModel : ObservableObject
{
    // The areas a shortcut can open into, in the order the picker lists them. The Utility Panel is absent
    // because it holds no document tabs.
    private static readonly List<WorkspaceArea> SelectableAreas =
    [
        WorkspaceArea.Main,
        WorkspaceArea.Bottom,
        WorkspaceArea.Side,
    ];

    private readonly IIconService _iconService;
    private readonly Func<ResourceKey, Task<bool>> _checkResourceExistsAsync;

    private IReadOnlyList<string>? _areaOptions;

    // The answer of the most recently started check, and how many checks have started. A check that finishes
    // after a later one started is dropped.
    private bool _resourceExists;
    private int _resourceCheckCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayName))]
    [NotifyPropertyChangedFor(nameof(IsResourceInvalid))]
    [NotifyPropertyChangedFor(nameof(IsResourceMissing))]
    [NotifyPropertyChangedFor(nameof(CanOpen))]
    private string _resource = string.Empty;

    [ObservableProperty]
    private string _description = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IconName))]
    private string _icon = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedAreaIndex))]
    private WorkspaceArea _area = WorkspaceArea.Main;

    [ObservableProperty]
    private bool _openOnLoad;

    [ObservableProperty]
    private bool _hasRailButton = true;

    /// <summary>
    /// The text the collapsed card shows. A shortcut is identified by the file it opens, so that is its
    /// name; text that is not a resource key is shown as typed, so a mistake is visible in the header.
    /// </summary>
    public string DisplayName
    {
        get
        {
            var resourceText = Resource.Trim();
            if (string.IsNullOrEmpty(resourceText))
            {
                return ProjectSettingsLabels.ShortcutUntitled;
            }

            if (!ResourceKey.TryCreate(resourceText, out var fileResource))
            {
                return resourceText;
            }

            return fileResource.ResourceName;
        }
    }

    /// <summary>
    /// The icon the card and the rail button draw, which is the default shortcut icon while the shortcut
    /// names none.
    /// </summary>
    public string IconName => DocumentShortcutIcon.Resolve(_iconService, Icon);

    /// <summary>
    /// True when the shortcut names something that is not a resource key, so there is nothing for it to
    /// open. A blank resource is unconfigured rather than wrong, so it does not report as invalid.
    /// </summary>
    public bool IsResourceInvalid
    {
        get
        {
            var resourceText = Resource.Trim();
            if (string.IsNullOrEmpty(resourceText))
            {
                return false;
            }

            return !ResourceKey.IsValidKey(resourceText);
        }
    }

    /// <summary>
    /// True when the shortcut names a well-formed resource key that the project does not hold, so the
    /// card can say so. The shortcut is still kept, the file being one the project may yet gain.
    /// </summary>
    public bool IsResourceMissing
    {
        get
        {
            if (TryGetFileResource() is null)
            {
                return false;
            }

            return !_resourceExists;
        }
    }

    /// <summary>
    /// The areas the picker offers, in SelectableAreas order. Built on first read, because the labels are
    /// localized and the view models are also built outside the running application.
    /// </summary>
    public IReadOnlyList<string> AreaOptions =>
        _areaOptions ??= SelectableAreas.Select(ProjectSettingsLabels.WorkspaceAreaName).ToList();

    /// <summary>
    /// The picker's selected row, over the area the shortcut holds.
    /// </summary>
    public int SelectedAreaIndex
    {
        get
        {
            var index = SelectableAreas.IndexOf(Area);

            // An area the picker does not offer shows as the main area.
            return index < 0 ? 0 : index;
        }
        set
        {
            // A picker with no selection reports -1. Ignoring that leaves the area the shortcut holds
            // rather than clearing it to the default.
            if (value < 0
                || value >= SelectableAreas.Count)
            {
                return;
            }

            Area = SelectableAreas[value];
        }
    }

    /// <summary>
    /// True when the shortcut names a resource the project holds, so it can be opened to check it is the
    /// intended file. A shortcut may name a file the project has yet to gain, which cannot be opened yet.
    /// </summary>
    public bool CanOpen
    {
        get
        {
            if (TryGetFileResource() is null)
            {
                return false;
            }

            return _resourceExists;
        }
    }

    /// <summary>
    /// The resource the shortcut names, or null when it names none, or names something that is not a
    /// resource key. An empty key parses, so a card that has not been filled in yet reports null here.
    /// </summary>
    public ResourceKey? TryGetFileResource()
    {
        var resourceText = Resource.Trim();
        if (string.IsNullOrEmpty(resourceText))
        {
            return null;
        }

        if (!ResourceKey.TryCreate(resourceText, out var fileResource))
        {
            return null;
        }

        return fileResource;
    }

    public string OpenTooltip => ProjectSettingsLabels.ShortcutOpenTooltip;
    public string BrowseTooltip => ProjectSettingsLabels.ShortcutBrowseTooltip;
    public string AreaLabel => ProjectSettingsLabels.ShortcutAreaLabel;
    public string AreaDescription => ProjectSettingsLabels.ShortcutAreaDescription;
    public string OpenOnLoadLabel => ProjectSettingsLabels.ShortcutOpenOnLoadLabel;
    public string OpenOnLoadDescription => ProjectSettingsLabels.ShortcutOpenOnLoadDescription;
    public string OpenOnLoadTooltip => ProjectSettingsLabels.ShortcutOpenOnLoadTooltip;
    public string RailButtonLabel => ProjectSettingsLabels.ShortcutRailButtonLabel;
    public string RailButtonDescription => ProjectSettingsLabels.ShortcutRailButtonDescription;
    public string RailButtonTooltip => ProjectSettingsLabels.ShortcutRailButtonTooltip;
    public string IconLabel => ProjectSettingsLabels.ShortcutIconLabel;
    public string IconDescription => ProjectSettingsLabels.ShortcutIconDescription;
    public string ResourceLabel => ProjectSettingsLabels.ShortcutResourceLabel;
    public string ResourceDescription => ProjectSettingsLabels.ShortcutResourceDescription;
    public string DescriptionLabel => ProjectSettingsLabels.ShortcutDescriptionLabel;
    public string DescriptionDescription => ProjectSettingsLabels.ShortcutDescriptionDescription;
    public string InvalidResourceText => ProjectSettingsLabels.ShortcutInvalidResource;
    public string MissingResourceText => ProjectSettingsLabels.ShortcutMissingResource;

    public DocumentShortcutViewModel(IIconService iconService, Func<ResourceKey, Task<bool>> checkResourceExistsAsync)
    {
        _iconService = iconService;
        _checkResourceExistsAsync = checkResourceExistsAsync;
    }

    partial void OnResourceChanged(string value)
    {
        _ = CheckResourceExistsAsync();
    }

    // Checks whether the named resource exists, then updates IsResourceMissing and CanOpen. A check that finishes
    // after the resource changed again is dropped.
    private async Task CheckResourceExistsAsync()
    {
        _resourceCheckCount++;
        var resourceCheck = _resourceCheckCount;

        var fileResource = TryGetFileResource();
        var resourceExists = fileResource is not null
            && await _checkResourceExistsAsync(fileResource.Value);

        if (resourceCheck != _resourceCheckCount)
        {
            return;
        }

        _resourceExists = resourceExists;
        OnPropertyChanged(nameof(IsResourceMissing));
        OnPropertyChanged(nameof(CanOpen));
    }

    /// <summary>
    /// The config entry for this shortcut.
    /// </summary>
    public DocumentShortcut ToDocumentShortcut()
    {
        return new DocumentShortcut
        {
            Resource = Resource.Trim(),
            Description = Description.Trim(),
            Icon = Icon.Trim(),
            Area = Area,
            HasRailButton = HasRailButton,
            OpenOnLoad = OpenOnLoad
        };
    }
}
