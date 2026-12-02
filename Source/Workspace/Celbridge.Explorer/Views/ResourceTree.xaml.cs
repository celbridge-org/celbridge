using Celbridge.Commands;
using Celbridge.DataTransfer;
using Celbridge.Dialog;
using Celbridge.Documents;
using Celbridge.Explorer.Menu;
using Celbridge.Explorer.Models;
using Celbridge.Explorer.ViewModels;
using Celbridge.Platform;
using Celbridge.UserInterface;
using Celbridge.UserInterface.ContextMenu;
using Celbridge.UserInterface.Services;
using Celbridge.Workspace;
using Microsoft.Extensions.Localization;
using Windows.Foundation;

namespace Celbridge.Explorer.Views;

/// <summary>
/// A custom tree control built on ListView, because TreeView is not flexible enough.
/// </summary>
public sealed partial class ResourceTree : UserControl
{
    private readonly ICommandService _commandService;
    private readonly IDialogService _dialogService;
    private readonly IResourceTransferService _resourceTransferService;
    private readonly IResourceOperationService _operationService;
    private readonly ISidecarService _sidecarService;
    private readonly IDocumentsService _documentsService;
    private readonly IMenuBuilder<ExplorerMenuContext> _menuBuilder;
    private readonly IDataTransferService _dataTransferService;
    private readonly IPlatformInfo _platformInfo;
    private readonly IStringLocalizer _stringLocalizer;
    private double _savedScrollOffset;
    private bool _scrollRestorePending;
    private ResourceKey? _pendingScrollTarget;
    private bool _treeHadFocusBeforeRebuild;

    public ResourceTreeViewModel ViewModel { get; }

    public ResourceTree()
    {
        this.InitializeComponent();

        ViewModel = ServiceLocator.AcquireService<ResourceTreeViewModel>();
        _commandService = ServiceLocator.AcquireService<ICommandService>();
        _dialogService = ServiceLocator.AcquireService<IDialogService>();
        _menuBuilder = ServiceLocator.AcquireService<IMenuBuilder<ExplorerMenuContext>>();
        _platformInfo = ServiceLocator.AcquireService<IPlatformInfo>();
        _stringLocalizer = ServiceLocator.AcquireService<IStringLocalizer>();

        var workspaceWrapper = ServiceLocator.AcquireService<IWorkspaceWrapper>();
        _resourceTransferService = workspaceWrapper.WorkspaceService.ResourceService.Transfers;
        _operationService = workspaceWrapper.WorkspaceService.ResourceService.Operations;
        _sidecarService = workspaceWrapper.WorkspaceService.ResourceService.Sidecars;
        _documentsService = workspaceWrapper.WorkspaceService.DocumentsService;
        _dataTransferService = workspaceWrapper.WorkspaceService.DataTransferService;

        _listPointerPressedHandler = ResourceListView_PointerPressed;
        ConfigurePointerDrag();

        // A context menu opened near the panel edge reaches into the document area.
        var overlayFlyoutSupport = ServiceLocator.AcquireService<IOverlayFlyoutSupport>();
        overlayFlyoutSupport.Apply(ResourceContextMenu);

        Loaded += ResourceTree_Loaded;
        Unloaded += ResourceTree_Unloaded;
    }

    private void ResourceTree_Loaded(object sender, RoutedEventArgs e)
    {
        ViewModel.SelectionRequested += OnSelectionRequested;
        ViewModel.PreBuildResourceTree += OnPreBuildResourceTree;
        ViewModel.PostBuildResourceTree += OnPostBuildResourceTree;
        RegisterAsDropTarget();

        _ = ViewModel.OnLoadedAsync();
    }

    private void ResourceTree_Unloaded(object sender, RoutedEventArgs e)
    {
        ViewModel.SelectionRequested -= OnSelectionRequested;
        ViewModel.PreBuildResourceTree -= OnPreBuildResourceTree;
        ViewModel.PostBuildResourceTree -= OnPostBuildResourceTree;

        // The pending restore is waiting on a layout pass that will not come once the tree is out of
        // the visual tree.
        if (_scrollRestorePending)
        {
            _scrollRestorePending = false;
            ResourceListView.LayoutUpdated -= OnResourceListLayoutUpdated;
        }
        _pendingScrollTarget = null;

        UnregisterAsDropTarget();
        ViewModel.OnUnloaded();
    }

    private void OnPreBuildResourceTree()
    {
        // While a restore is outstanding the live offset has already been reset by the previous
        // collection swap, so reading it again would save a zero over the user's actual position.
        if (!_scrollRestorePending)
        {
            _savedScrollOffset = GetScrollOffset();
        }

        // Snapshot before TreeItems is replaced, while focus is still on the row the rebuild will destroy.
        _treeHadFocusBeforeRebuild = IsResourceListFocused();
    }

    private void OnPostBuildResourceTree()
    {
        // Restoring the offset needs the replacement rows measured, so it waits for the next layout
        // pass. Forcing one here with UpdateLayout cost tens of milliseconds per rebuild, independent
        // of how many rows the tree held.
        if (!_scrollRestorePending)
        {
            _scrollRestorePending = true;
            ResourceListView.LayoutUpdated += OnResourceListLayoutUpdated;
        }

        // A rebuild destroys the focused row, and the built-in-drag heads (Windows) rescue focus to chrome
        // outside the Explorer panel, dropping the panel's focused state and unlighting the utility rail
        // button. Re-focus the tree so the central focus tracker re-reports the Explorer panel. This covers
        // any rebuild while the tree was focused (undo/redo, rename, delete) plus a move whose OS drag loop
        // dropped tree focus before the snapshot above ran.
        if (_treeHadFocusBeforeRebuild || _restoreTreeFocusAfterMove)
        {
            _restoreTreeFocusAfterMove = false;
            FocusTree();
        }
    }

    private void OnResourceListLayoutUpdated(object? sender, object e)
    {
        ResourceListView.LayoutUpdated -= OnResourceListLayoutUpdated;
        _scrollRestorePending = false;

        SetScrollOffset(_savedScrollOffset);

        if (_pendingScrollTarget is not null)
        {
            // The scroll viewer applies the restored offset on a later frame. The scroll to the row waits for that
            // frame, so the scroll starts from the restored offset.
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, ScrollToPendingTarget);
        }
    }

    // Scrolls the list until the item's row is in view. A rebuild resets the list to the top. The next layout pass
    // then restores the old offset. While the restore is pending, the scroll to the row waits for the restore. A row
    // already in view at the old offset then leaves the list at the old offset.
    private void ScrollItemIntoView(ResourceViewItem item)
    {
        if (_scrollRestorePending)
        {
            _pendingScrollTarget = item.Resource;
            return;
        }

        _pendingScrollTarget = null;
        ResourceListView.ScrollIntoView(item);
    }

    private void ScrollToPendingTarget()
    {
        // A later rebuild's restore scrolls to the target when that restore runs.
        if (_scrollRestorePending
            || _pendingScrollTarget is not ResourceKey target)
        {
            return;
        }

        _pendingScrollTarget = null;

        var items = ViewModel.FindItemsByResourceKeys([target]);
        if (items.Count > 0)
        {
            ResourceListView.ScrollIntoView(items[0]);
        }
    }

    // Whether keyboard focus currently rests on the resource list or one of its rows.
    private bool IsResourceListFocused()
    {
        if (XamlRoot is null)
        {
            return false;
        }

        var focusedElement = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(XamlRoot) as DependencyObject;
        while (focusedElement is not null)
        {
            if (ReferenceEquals(focusedElement, ResourceListView))
            {
                return true;
            }

            focusedElement = VisualTreeHelper.GetParent(focusedElement);
        }

        return false;
    }

    private void OnSelectionRequested(List<ResourceKey> resourceKeys)
    {
        ResourceListView.SelectedItems.Clear();

        var items = ViewModel.FindItemsByResourceKeys(resourceKeys);
        foreach (var item in items)
        {
            ResourceListView.SelectedItems.Add(item);
        }
    }

    public List<ResourceKey> GetSelectedResources()
    {
        return ViewModel.GetSelectedResourceKeys();
    }

    public void FocusTree()
    {
        // A deliberate gesture (utility-rail selection, panel title-bar click) moving keyboard focus
        // into the tree, so the central PanelFocusTracker reports the panel.
        ResourceListView.Focus(FocusState.Pointer);
    }

    public async Task<Result> SelectResources(List<ResourceKey> resources)
    {
        if (resources.Count == 0)
        {
            return Result.Ok();
        }

        // Expand the folders above every resource before selecting any, since revealing a resource can
        // replace the rows.
        var revealResult = await ViewModel.RevealResourcesAsync(resources);

        // Clear current selection and add matching items
        ResourceListView.SelectedItems.Clear();

        var items = ViewModel.FindItemsByResourceKeys(resources);
        foreach (var item in items)
        {
            ResourceListView.SelectedItems.Add(item);
        }

        if (items.Count > 0)
        {
            ScrollItemIntoView(items[0]);
        }

        return revealResult;
    }

    public async Task RefreshTreeAsync()
    {
        await ViewModel.RefreshAsync();
    }

    public async Task SetFolderExpandedAsync(ResourceKey folder, bool isExpanded)
    {
        await ViewModel.SetFolderExpandedAsync(folder, isExpanded);
    }

    private double GetScrollOffset()
    {
        try
        {
            var scrollViewer = FindScrollViewer(ResourceListView);
            return scrollViewer?.VerticalOffset ?? 0;
        }
        catch (Exception)
        {
            // Ignore exceptions during shutdown when visual tree is being torn down
            return 0;
        }
    }

    private void SetScrollOffset(double offset)
    {
        try
        {
            var scrollViewer = FindScrollViewer(ResourceListView);
            scrollViewer?.ChangeView(null, offset, null, disableAnimation: true);
        }
        catch (Exception)
        {
            // Ignore exceptions during shutdown when visual tree is being torn down
        }
    }

    private ScrollViewer? FindScrollViewer(DependencyObject parent)
    {
        try
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is ScrollViewer scrollViewer)
                {
                    return scrollViewer;
                }
                var result = FindScrollViewer(child);
                if (result != null)
                {
                    return result;
                }
            }
        }
        catch (Exception)
        {
            // Ignore exceptions during shutdown when visual tree is being torn down
        }
        return null;
    }

    private void ListView_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        // Get the item at the tap position (works for both selectable and non-selectable items like root)
        var position = e.GetPosition(ResourceListView);
        var tappedItem = FindItemAtPosition(position);

        if (tappedItem != null)
        {
            OpenResource(tappedItem);
        }
    }

    private void ExpanderButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button)
        {
            return;
        }

        if (button.DataContext is not ResourceViewItem item)
        {
            return;
        }

        _ = ViewModel.ToggleExpandAsync(item);
    }

    private void OpenResource(ResourceViewItem item)
    {
        if (item.IsFolder)
        {
            // Double-clicking the project folder opens it in the system file manager
            if (item.IsProjectFolder)
            {
                _commandService.Execute<IOpenFileManagerCommand>(command =>
                {
                    command.Resource = item.Resource;
                });
            }
            else
            {
                _ = ViewModel.ToggleExpandAsync(item);
            }
        }
        else
        {
            _commandService.Execute<IOpenDocumentCommand>(command =>
            {
                command.FileResource = item.Resource;
            });
        }
    }

    private void ListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // Filter out the project folder from selection - it should not be selectable
        var projectFolderItem = ResourceListView.SelectedItems
            .OfType<ResourceViewItem>()
            .FirstOrDefault(item => item.IsProjectFolder);

        if (projectFolderItem != null)
        {
            ResourceListView.SelectedItems.Remove(projectFolderItem);
            return; // Selection changed event will fire again after removal
        }

        // Update the ViewModel with the current selection (also sends notification)
        var selectedItems = ResourceListView.SelectedItems.OfType<ResourceViewItem>().ToList();
        ViewModel.UpdateSelectedItems(selectedItems);

        RepaintSelectionVisuals(e);
    }

    // On the macOS Skia head a row's selection visual state is set on selection change but the row is not
    // repainted until a later pointer event, so the highlight lags a click. Re-assert the visual state on
    // the changed containers (deferred so it runs after the ListView's own selection handling) to repaint
    // immediately. No-op elsewhere.
    private void RepaintSelectionVisuals(SelectionChangedEventArgs e)
    {
        if (!_platformInfo.RequiresMacOSSelectionRepaint)
        {
            return;
        }

        var changedItems = e.AddedItems.Concat(e.RemovedItems).ToList();

        DispatcherQueue.TryEnqueue(() =>
        {
            foreach (var item in changedItems)
            {
                if (ResourceListView.ContainerFromItem(item) is ListViewItem container)
                {
                    var state = container.IsSelected ? "Selected" : "Normal";
                    VisualStateManager.GoToState(container, state, false);

                    // GoToState alone sets the brush but the Skia row is not repainted until a pointer
                    // event. Forcing a re-measure re-renders the container with its current visual now.
                    container.InvalidateMeasure();
                    container.InvalidateArrange();
                }
            }
        });
    }

    private void ListView_Tapped(object sender, TappedRoutedEventArgs e)
    {
        // Clear selection when tapping in empty area (not on an item)
        var position = e.GetPosition(ResourceListView);
        var clickedItem = FindItemAtPosition(position);

        if (clickedItem == null)
        {
            ResourceListView.SelectedItems.Clear();
        }

        // Ensure ListView keeps focus for keyboard navigation
        FocusIntent.RestoreFocus(ResourceListView);
    }

    // Finds the folder for a drop or a new resource. A folder row targets the folder, and a file row targets the
    // file's parent folder. Empty space below the rows targets the project folder.
    private static ResourceKey ResolveDropTargetFolder(ResourceViewItem? item)
    {
        if (item is null)
        {
            return ResourceKey.Empty;
        }

        return item.IsFolder
            ? item.Resource
            : item.Resource.GetParent();
    }

    private ResourceViewItem? FindItemAtPosition(Point position)
    {
        foreach (var item in ViewModel.TreeItems)
        {
            var container = ResourceListView.ContainerFromItem(item) as ListViewItem;
            if (container != null)
            {
                var bounds = container.TransformToVisual(ResourceListView)
                    .TransformBounds(new Rect(0, 0, container.ActualWidth, container.ActualHeight));
                if (bounds.Contains(position))
                {
                    return item;
                }
            }
        }
        return null;
    }

    /// <summary>
    /// Adds a file to the currently selected folder (or the project folder if nothing selected).
    /// </summary>
    public void NewFileToSelectedFolder()
    {
        var destFolderResource = ViewModel.GetSelectedResourceFolder();

        _commandService.Execute<ICreateResourceDialogCommand>(command =>
        {
            command.ResourceType = ResourceType.File;
            command.DestFolderResource = destFolderResource;
        });
    }

    /// <summary>
    /// Adds a folder to the currently selected folder (or the project folder if nothing selected).
    /// </summary>
    public void NewFolderToSelectedFolder()
    {
        var destFolderResource = ViewModel.GetSelectedResourceFolder();

        _commandService.Execute<ICreateResourceDialogCommand>(command =>
        {
            command.ResourceType = ResourceType.Folder;
            command.DestFolderResource = destFolderResource;
        });
    }

    /// <summary>
    /// Returns true if the tree is drawing the resources it hides by default.
    /// </summary>
    public bool ShowHiddenFiles => ViewModel.ShowHiddenFiles;

    /// <summary>
    /// Shows or stops showing the hidden resources.
    /// </summary>
    public async Task ToggleShowHiddenFilesAsync()
    {
        await ViewModel.ToggleShowHiddenFilesAsync();
    }

    public async Task CollapseAllFoldersAsync()
    {
        await ViewModel.CollapseAllFoldersAsync();
    }
}
