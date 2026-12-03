using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using Celbridge.Dialog;
using Celbridge.Projects;
using Celbridge.Documents;
using Celbridge.UserInterface;
using Celbridge.Utilities;

namespace Celbridge.ProjectSettings.ViewModels;

/// <summary>
/// Drives the Shortcuts section: the project files a shortcut opens as documents, from a Utility Rail
/// button, when the project loads, or both. The cards are the order the rail draws them in.
/// </summary>
public class DocumentShortcutsSectionViewModel : ProjectSettingsSectionViewModel
{
    private readonly IIconService _iconService;
    private readonly IDialogService _dialogService;

    // Set while the section rebuilds itself from the config, so populating the collection does not write
    // what it just read back into the draft.
    private bool _suppressCommit;

    public ObservableCollection<DocumentShortcutViewModel> Shortcuts { get; } = new();

    public override string EmptyText => ProjectSettingsLabels.ShortcutsEmpty;

    public string AddShortcutText => ProjectSettingsLabels.AddShortcut;

    public DocumentShortcutsSectionViewModel(
        ProjectSettingsContext context,
        IIconService iconService,
        IDialogService dialogService)
        : base(context)
    {
        _iconService = iconService;
        _dialogService = dialogService;

        Shortcuts.CollectionChanged += Shortcuts_CollectionChanged;
    }

    public override void Load()
    {
        var config = GetConfig();

        _suppressCommit = true;
        try
        {
            // Clearing raises a reset, which reports no old items, so the outgoing cards are detached here.
            foreach (var shortcut in Shortcuts)
            {
                shortcut.PropertyChanged -= Shortcut_PropertyChanged;
            }

            Shortcuts.Clear();

            if (config is not null)
            {
                foreach (var documentShortcut in config.DocumentShortcuts)
                {
                    Shortcuts.Add(CreateShortcut(documentShortcut));
                }
            }
        }
        finally
        {
            _suppressCommit = false;
        }
    }

    /// <summary>
    /// Appends a blank shortcut for the user to fill in. Called by the card list's add button.
    /// </summary>
    public void AddShortcut()
    {
        var documentShortcut = new DocumentShortcut
        {
            Resource = string.Empty
        };

        Shortcuts.Add(CreateShortcut(documentShortcut));
    }

    /// <summary>
    /// Replaces a shortcut's resource with one chosen from the project.
    /// </summary>
    public async Task PickResourceAsync(DocumentShortcutViewModel shortcut)
    {
        // No extension filter: a shortcut opens whatever editor the file resolves to, so every file is a
        // candidate. The picker opens with the shortcut's file selected.
        ResourceKey.TryCreate(shortcut.Resource, out var shortcutResource);
        var options = new ResourcePickerOptions
        {
            Mode = ResourcePickerMode.Open,
            DefaultResource = shortcutResource,
            Title = ProjectSettingsLabels.ShortcutPickerTitle
        };

        var pickResult = await _dialogService.ShowResourcePickerDialogAsync(options);

        // The dialog reports a dismissal as a failure, so the shortcut keeps the resource it had.
        if (pickResult.IsFailure)
        {
            return;
        }

        // The bare path, so a picked resource reads the same as a typed one.
        shortcut.Resource = pickResult.Value.Path;
    }

    /// <summary>
    /// Opens a shortcut's document in the area the shortcut declares, so the shortcut can be checked before
    /// the project is reloaded.
    /// </summary>
    public void OpenShortcut(DocumentShortcutViewModel shortcut)
    {
        var fileResource = shortcut.TryGetFileResource();
        if (fileResource is null)
        {
            return;
        }

        CommandService.Execute<IOpenDocumentCommand>(command =>
        {
            command.FileResource = fileResource.Value;
            command.TargetSection = shortcut.Area.GetPrimaryDocumentSection();
        });
    }

    private DocumentShortcutViewModel CreateShortcut(DocumentShortcut documentShortcut)
    {
        var shortcut = new DocumentShortcutViewModel(_iconService, ResourceExistsAsync)
        {
            Resource = documentShortcut.Resource,
            Description = documentShortcut.Description,
            Icon = documentShortcut.Icon,
            Area = documentShortcut.Area,
            OpenOnLoad = documentShortcut.OpenOnLoad,
            HasRailButton = documentShortcut.HasRailButton
        };

        return shortcut;
    }

    // Returns true if the resource exists on disk. A card reports its file as missing when this is false.
    private async Task<bool> ResourceExistsAsync(ResourceKey fileResource)
    {
        var resourceFileSystem = WorkspaceService?.ResourceService.FileSystem;
        if (resourceFileSystem is null)
        {
            // A missing-file warning needs a workspace to check against, so the card treats the file as present.
            return true;
        }

        var getResult = await resourceFileSystem.GetResourceItemAsync(fileResource);
        return getResult.IsSuccess;
    }

    // The card list adds, deletes and reorders through the collection, so every one of those lands here.
    private void Shortcuts_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
        {
            foreach (DocumentShortcutViewModel shortcut in e.OldItems)
            {
                shortcut.PropertyChanged -= Shortcut_PropertyChanged;
            }
        }

        if (e.NewItems is not null)
        {
            foreach (DocumentShortcutViewModel shortcut in e.NewItems)
            {
                shortcut.PropertyChanged += Shortcut_PropertyChanged;
            }
        }

        Commit();
    }

    private void Shortcut_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // The stored properties only. A card also reports the display properties derived from these,
        // which carry no edit of their own.
        if (e.PropertyName != nameof(DocumentShortcutViewModel.Resource)
            && e.PropertyName != nameof(DocumentShortcutViewModel.Description)
            && e.PropertyName != nameof(DocumentShortcutViewModel.Icon)
            && e.PropertyName != nameof(DocumentShortcutViewModel.Area)
            && e.PropertyName != nameof(DocumentShortcutViewModel.OpenOnLoad)
            && e.PropertyName != nameof(DocumentShortcutViewModel.HasRailButton))
        {
            return;
        }

        Commit();
    }

    // Writes the whole list to the draft, because deleting and reordering both rewrite it.
    private void Commit()
    {
        if (_suppressCommit)
        {
            return;
        }

        var documentShortcuts = Shortcuts
            .Select(shortcut => shortcut.ToDocumentShortcut())
            .ToList();

        EditConfig(draft => draft.SetDocumentShortcuts(documentShortcuts));
    }
}
