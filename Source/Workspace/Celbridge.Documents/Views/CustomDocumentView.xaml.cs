using Celbridge.Documents.ViewModels;
using Celbridge.Messaging;
using Celbridge.Packages;
using Celbridge.WebHost;
using Celbridge.Workspace;

namespace Celbridge.Documents.Views;

/// <summary>
/// Document view for contribution-based editors, hosted via a WebView2. A thin adapter over
/// CustomEditorController: it satisfies the DocumentView contract (open, save timer, close, editor-state
/// persistence) and forwards the WebView-hosting work to the controller.
/// </summary>
public sealed partial class CustomDocumentView : DocumentView
{
    private readonly IMessengerService _messengerService;
    private readonly CustomDocumentViewModel _viewModel;
    private readonly CustomEditorController _controller;

    protected override DocumentViewModel DocumentViewModel => _viewModel;

    /// <summary>
    /// The resolved editor that configures this view.
    /// Must be set before LoadContent() is called.
    /// </summary>
    public ResolvedEditor? ResolvedEditor { get; set; }

    public CustomDocumentView(
        IServiceProvider serviceProvider,
        IMessengerService messengerService)
    {
        _messengerService = messengerService;
        _viewModel = serviceProvider.GetRequiredService<CustomDocumentViewModel>();

        this.InitializeComponent();

        var focusContext = new CustomEditorFocusContext(
            FocusPanelId.Documents,
            () => _messengerService.Send(new DocumentViewFocusedMessage(_viewModel.FileResource, IsTabClick: false)));

        _controller = new CustomEditorController(
            serviceProvider,
            _viewModel,
            CustomWebViewContainer,
            focusContext);
    }

    public override bool HasUnsavedChanges => _viewModel.HasUnsavedChanges;

    public override Result<bool> UpdateSaveTimer(double deltaTime)
    {
        return _viewModel.UpdateSaveTimer(deltaTime);
    }

    protected override async Task<Result<WorkspaceItemSaveOutcome>> SaveDocumentContentAsync(WorkspaceItemSaveReason reason)
    {
        return await _controller.SaveContentAsync(reason);
    }

    public override async Task WriteReceivedContentAsync()
    {
        await _controller.WriteReceivedContentAsync();
    }

    protected override void OnWritableStateChanged()
    {
        _controller.SetWritableState(WritableState);
    }

    public override void SetPresentedSize(double width, double height)
    {
        _controller.SetPresentedSize(width, height);
    }

    public override void SetAccessibleName(string name)
    {
        _controller.SetAccessibleName(name);
    }

    public override async Task<Result> SetFileResource(ResourceKey fileResource)
    {
        var previousResource = FileResource;

        var setResult = await base.SetFileResource(fileResource);
        if (setResult.IsFailure)
        {
            return setResult;
        }

        // A rename reuses this view, so its web view follows the resource.
        _controller.SetResource(FileResource);

        // The page keeps the name and path it opened with, so it is told the new ones.
        if (!previousResource.IsEmpty
            && previousResource != FileResource)
        {
            _controller.NotifyRenamed();
        }

        return setResult;
    }

    public override async Task<Result> LoadContent()
    {
        if (ResolvedEditor is null)
        {
            return Result.Fail("Cannot initialize custom view: the resolved editor is not set");
        }

        return await _controller.InitializeAsync(ResolvedEditor);
    }

    public override Task<Result> ReloadContent()
    {
        // The editor's page reads the file again and stays open, so the document keeps its view state.
        _viewModel.RequestReload();

        return Task.FromResult(Result.Ok());
    }

    public override async Task<Result> NavigateToLocation(string location)
    {
        return await _controller.NavigateToLocationAsync(location);
    }

    public override async Task<Result> ApplyEdits(IReadOnlyList<RangeEdit> edits)
    {
        return await _controller.ApplyEditsAsync(edits);
    }

    public override async Task<string?> TrySaveEditorStateAsync()
    {
        return await _controller.TrySaveEditorStateAsync();
    }

    public override async Task CompleteOpenAsync(string? editorState)
    {
        if (editorState is null)
        {
            return;
        }

        await _controller.RestoreEditorStateAsync(editorState);
    }

    public override WebViewHealth GetHealth() => _controller.GetHealth();

    public override WorkspaceItemPip? Pip => _controller.Pip;

    public override async Task PrepareToClose()
    {
        _messengerService.UnregisterAll(this);

        _controller.Teardown();

        _viewModel.Cleanup();

        await base.PrepareToClose();
    }

    public override IEditTarget EditTarget => _controller;

    // The editor page owns the find UI, so the host's Find affordance drives it over the bridge rather
    // than drawing a find bar of its own.
    public override bool CanFind => _controller.CanFind;

    public override bool TryBeginFind() => _controller.TryBeginFind();

    public override void FocusDocument()
    {
        _controller.FocusWebView();
    }
}
