using Celbridge.Documents.ViewModels;
using Celbridge.Messaging;
using Celbridge.WebHost;
using Celbridge.Workspace;

namespace Celbridge.Documents.Views;

public abstract partial class DocumentView : UserControl, IDocumentView
{
    private IRootHandlerRegistry? _rootHandlers;
    private IResourceFileSystem? _resourceFileSystem;

    /// <summary>
    /// Provides access to the root handler registry for resolving resource keys.
    /// Lazily initialized from the workspace wrapper.
    /// </summary>
    protected IRootHandlerRegistry RootHandlers
    {
        get
        {
            if (_rootHandlers is null)
            {
                var workspaceWrapper = ServiceLocator.AcquireService<IWorkspaceWrapper>();
                _rootHandlers = workspaceWrapper.WorkspaceService.ResourceService.RootHandlers;
            }
            return _rootHandlers;
        }
    }

    /// <summary>
    /// Provides access to the resource file-system gateway.
    /// Lazily initialized from the workspace wrapper.
    /// </summary>
    protected IResourceFileSystem ResourceFileSystem
    {
        get
        {
            if (_resourceFileSystem is null)
            {
                var workspaceWrapper = ServiceLocator.AcquireService<IWorkspaceWrapper>();
                _resourceFileSystem = workspaceWrapper.WorkspaceService.ResourceService.FileSystem;
            }
            return _resourceFileSystem;
        }
    }

    /// <summary>
    /// Returns the ViewModel for this document view.
    /// Used by the base class to provide default SetFileResource and FileResource implementations.
    /// </summary>
    protected abstract DocumentViewModel DocumentViewModel { get; }

    public virtual ResourceKey FileResource => DocumentViewModel.FileResource;

    private EditorId _editorId = EditorId.Empty;

    // Set once by the constructing factory. Throws on any subsequent set.
    public EditorId EditorId
    {
        get => _editorId;
        set
        {
            if (!_editorId.IsEmpty)
            {
                throw new InvalidOperationException(
                    $"DocumentView.EditorId is set once and immutable thereafter. " +
                    $"Current value: '{_editorId}'; attempted to set: '{value}'.");
            }
            _editorId = value;
        }
    }

    /// <summary>
    /// Validates that the resource exists on disk, then sets the ViewModel properties. Subclasses that override this
    /// must call base first.
    /// </summary>
    public virtual async Task<Result> SetFileResource(ResourceKey fileResource)
    {
        var resolveResult = RootHandlers.ResolveResourcePath(fileResource);
        if (resolveResult.IsFailure)
        {
            return Result.Fail($"Failed to resolve path for resource: '{fileResource}'")
                .WithErrors(resolveResult);
        }
        var filePath = resolveResult.Value;

        var infoResult = await ResourceFileSystem.GetInfoAsync(fileResource);
        if (infoResult.IsFailure
            || infoResult.Value.Kind != StorageItemKind.File)
        {
            return Result.Fail($"File resource does not exist on disk: {fileResource}");
        }

        DocumentViewModel.FileResource = fileResource;
        DocumentViewModel.FilePath = filePath;

        return Result.Ok();
    }

    public abstract Task<Result> LoadContent();

    /// <summary>
    /// Loads the content again.
    /// </summary>
    public virtual Task<Result> ReloadContent()
    {
        return LoadContent();
    }

    public WritableState WritableState { get; private set; } = WritableState.Writable;

    public void SetWritableState(WritableState state)
    {
        if (WritableState == state)
        {
            return;
        }

        WritableState = state;
        OnWritableStateChanged();
    }

    /// <summary>
    /// Hook for concrete views to apply a writable-state change to their native editor surface.
    /// </summary>
    protected virtual void OnWritableStateChanged()
    {
    }

    public virtual bool HasUnsavedChanges => false;

    public virtual Result<bool> UpdateSaveTimer(double deltaTime)
    {
        throw new NotImplementedException();
    }

    /// <summary>
    /// Saves the document and sends a DocumentSaveCompletedMessage once the content is written.
    /// </summary>
    public async Task<Result<WorkspaceItemSaveOutcome>> SaveAsync(WorkspaceItemSaveReason reason)
    {
        var result = await SaveDocumentContentAsync(reason);
        if (result.IsSuccess
            && result.Value == WorkspaceItemSaveOutcome.Saved)
        {
            var messengerService = ServiceLocator.AcquireService<IMessengerService>();
            var message = new DocumentSaveCompletedMessage(FileResource);
            messengerService.Send(message);
        }

        return result;
    }

    /// <summary>
    /// Override this method to implement document-specific save logic.
    /// </summary>
    protected virtual async Task<Result<WorkspaceItemSaveOutcome>> SaveDocumentContentAsync(WorkspaceItemSaveReason reason)
    {
        await Task.CompletedTask;
        throw new NotImplementedException();
    }

    /// <summary>
    /// The base view writes the content within SaveAsync, so nothing is waiting to be written.
    /// </summary>
    public virtual async Task WriteReceivedContentAsync()
    {
        await Task.CompletedTask;
    }

    public virtual void SetPresentedSize(double width, double height)
    {
        // A view whose content the platform lays out needs no size until it is shown.
    }

    // Each document view sets the accessible name of the web view that shows its content.
    public abstract void SetAccessibleName(string name);

    public virtual async Task<Result> NavigateToLocation(string location)
    {
        // Default implementation does nothing - subclasses can override for document-specific navigation
        await Task.CompletedTask;
        return Result.Ok();
    }

    public virtual async Task<Result> ApplyEdits(IReadOnlyList<RangeEdit> edits)
    {
        await Task.CompletedTask;

        return Result.Fail("This editor does not edit text");
    }

    public virtual async Task<bool> CanClose()
    {
        await Task.CompletedTask;
        return true;
    }

    public virtual async Task PrepareToClose()
    {
        await Task.CompletedTask;

        if (ClearsEditTargetOnClose)
        {
            var focusService = ServiceLocator.AcquireService<IFocusService>();
            focusService.ClearEditTarget(EditTarget);
        }
    }

    public virtual async Task<string?> TrySaveEditorStateAsync()
    {
        await Task.CompletedTask;

        return null;
    }

    public virtual async Task CompleteOpenAsync(string? editorState)
    {
        await Task.CompletedTask;
    }

    public virtual bool DiscardsEditorStateOnClose => false;

    // Only a custom editor's page sets a pip.
    public virtual WorkspaceItemPip? Pip => null;

    // Each document view reports the health of the web view that shows its content.
    public abstract WebViewHealth GetHealth();

    // A document with no find of its own offers the host none, and leaves the find shortcut to its content.
    public virtual bool CanFind => false;

    public virtual bool TryBeginFind() => false;

    // Registers a hosted web view with the focus registry using the Documents-panel focus context the web-view
    // document editors share. releaseFocus drops the page's caret when focus leaves the page, and grantDomFocus
    // gives the caret back.
    protected void RegisterWebSurfaceFocus(
        IWebView webView,
        Action releaseFocus,
        Func<Task>? grantDomFocus = null)
    {
        // A subclass that assigns its edit target after registering would register nothing, which only
        // surfaces later as a failure to release the target on teardown.
        Guard.IsNotNull(EditTarget);

        var messengerService = ServiceLocator.AcquireService<IMessengerService>();
        var webViewFocusRegistry = ServiceLocator.AcquireService<IWebViewFocusRegistry>();

        var focusContext = new WebViewFocusContext(
            FocusPanelId.Documents,
            EditTarget: EditTarget,
            ReleaseFocus: releaseFocus,
            GrantDomFocus: grantDomFocus,
            OnFocusGained: () =>
                messengerService.Send(new DocumentViewFocusedMessage(FileResource, IsTabClick: false)));

        webViewFocusRegistry.Register(webView, focusContext);
    }

    public abstract IEditTarget EditTarget { get; }

    // False for a view that borrows its edit target from a longer-lived owner, which keeps using it after
    // this view closes.
    protected virtual bool ClearsEditTargetOnClose => true;

    // Web-view-hosted editors override this to give their web content focus and report it to the focus
    // service.
    public virtual void FocusDocument()
    {
    }
}
