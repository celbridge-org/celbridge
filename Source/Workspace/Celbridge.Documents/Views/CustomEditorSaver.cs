using Celbridge.Documents.Helpers;
using Celbridge.Host;
using Celbridge.Workspace;

namespace Celbridge.Documents.Views;

/// <summary>
/// Callbacks from a CustomEditorSaver into its custom editor. RequestSave asks the page to save and returns the page's
/// answer. WriteContent writes content to the file, with the latest change count included in the content.
/// </summary>
internal sealed record CustomEditorSaveCallbacks(
    Func<SaveRequestReason, Task<RequestSaveResult>> RequestSave,
    Func<string, long, Task<Result>> WriteContent,
    Func<long> GetChangeCount,
    Func<bool> HasUnsavedChanges);

/// <summary>
/// Saves a custom editor's content by asking the editor's page for it. Auto-save content waits for
/// WriteReceivedContentAsync, so the save pass writes it between commands. Content handed over once the document starts
/// closing is written at once. One save request is outstanding at a time.
/// </summary>
internal sealed class CustomEditorSaver
{
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    private readonly CustomEditorSaveCallbacks _callbacks;
    private readonly TimeProvider _timeProvider;

    private Task<Result<WorkspaceItemSaveOutcome>>? _currentSave;

    // The save request in progress. Any content handed over during the request answers that request.
    private SaveRequest? _activeRequest;

    private ReceivedContent? _receivedContent;

    private bool _isClosing;

    public CustomEditorSaver(CustomEditorSaveCallbacks callbacks, TimeProvider? timeProvider = null)
    {
        _callbacks = callbacks;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    /// Asks the page to save. An auto-save made while a request is outstanding returns that request's save.
    /// </summary>
    public Task<Result<WorkspaceItemSaveOutcome>> SaveAsync(WorkspaceItemSaveReason reason)
    {
        if (reason == WorkspaceItemSaveReason.Close)
        {
            return CloseAsync();
        }

        if (_currentSave is not null
            && !_currentSave.IsCompleted)
        {
            return _currentSave;
        }

        _currentSave = RequestSaveAsync(SaveRequestReason.AutoSave);

        return _currentSave;
    }

    /// <summary>
    /// Takes the content from the page's document/save call, and completes once the content is written. Content that
    /// answers a save request is known to include only the changes made before the request was sent. A page may take
    /// its content some time later. A change made in between keeps the document unsaved, so the document is saved
    /// again. Content saved without a request is known to include the changes made before the content arrives.
    /// </summary>
    public Task<Result> ReceiveContentAsync(string content)
    {
        var activeRequest = _activeRequest;

        // The page took this content before it read the file again, so the content is out of date.
        if (activeRequest?.IsDiscarded == true)
        {
            var discardedWrite = Task.FromResult(Result.Ok());
            activeRequest.SetWriteTask(discardedWrite);

            return discardedWrite;
        }

        var changeCount = activeRequest?.ChangeCount ?? _callbacks.GetChangeCount();

        Task<Result> writeTask;
        if (_isClosing)
        {
            writeTask = WriteAsync(content, changeCount);
        }
        else
        {
            // Content that is still waiting is out of date, so the new content replaces it. Both callers learn the
            // result of the one write.
            var completions = new List<TaskCompletionSource<Result>>();
            if (_receivedContent is not null)
            {
                completions.AddRange(_receivedContent.Completions);
            }

            var completion = new TaskCompletionSource<Result>(TaskCreationOptions.RunContinuationsAsynchronously);
            completions.Add(completion);

            _receivedContent = new ReceivedContent(content, changeCount, completions);
            writeTask = completion.Task;
        }

        activeRequest?.SetWriteTask(writeTask);

        return writeTask;
    }

    /// <summary>
    /// Writes the content of an auto-save, when content is waiting.
    /// </summary>
    public async Task WriteReceivedContentAsync()
    {
        var receivedContent = _receivedContent;
        if (receivedContent is null)
        {
            return;
        }

        _receivedContent = null;

        var writeResult = await WriteAsync(receivedContent.Content, receivedContent.ChangeCount);

        foreach (var completion in receivedContent.Completions)
        {
            completion.TrySetResult(writeResult);
        }
    }

    /// <summary>
    /// Drops the content waiting to be written, and any content that answers the save request in progress. Call this
    /// method when the document reloads from the file, since the file replaces the editor's content. The dropped
    /// saves complete without writing.
    /// </summary>
    public void DiscardReceivedContent()
    {
        if (_activeRequest is not null)
        {
            _activeRequest.IsDiscarded = true;
        }

        var receivedContent = _receivedContent;
        if (receivedContent is null)
        {
            return;
        }

        _receivedContent = null;

        foreach (var completion in receivedContent.Completions)
        {
            completion.TrySetResult(Result.Ok());
        }
    }

    // Writes any waiting content and lets an outstanding request finish. The page then gets a last request if the
    // document still has unsaved changes. When the outstanding request fails, the page gets no last request. A page
    // that has stopped answering then delays the close by one timeout at most. Until the close save completes, the
    // page's content is written as soon as it arrives. A docked utility stays open after the tab closes, so the
    // utility's later auto-saves wait for the save pass.
    private async Task<Result<WorkspaceItemSaveOutcome>> CloseAsync()
    {
        _isClosing = true;

        try
        {
            var outstandingSave = _currentSave;
            if (outstandingSave?.IsCompleted == true)
            {
                outstandingSave = null;
            }

            await WriteReceivedContentAsync();

            if (outstandingSave is not null)
            {
                var outstandingSaveResult = await outstandingSave;
                if (outstandingSaveResult.IsFailure)
                {
                    return outstandingSaveResult;
                }
            }

            if (!_callbacks.HasUnsavedChanges())
            {
                return WorkspaceItemSaveOutcome.Saved;
            }

            _currentSave = RequestSaveAsync(SaveRequestReason.Close);

            return await _currentSave;
        }
        finally
        {
            _isClosing = false;
        }
    }

    private async Task<Result<WorkspaceItemSaveOutcome>> RequestSaveAsync(SaveRequestReason reason)
    {
        var request = new SaveRequest
        {
            ChangeCount = _callbacks.GetChangeCount()
        };
        _activeRequest = request;

        try
        {
            return await AwaitAnswerAsync(request, reason);
        }
        finally
        {
            if (_activeRequest == request)
            {
                _activeRequest = null;
            }
        }
    }

    private async Task<Result<WorkspaceItemSaveOutcome>> AwaitAnswerAsync(SaveRequest request, SaveRequestReason reason)
    {
        Task<RequestSaveResult> answerTask;
        try
        {
            answerTask = _callbacks.RequestSave(reason);
        }
        catch (Exception exception)
        {
            return Result.Fail("The editor could not be asked to save")
                .WithException(exception);
        }

        // The timeout covers only the wait for the page. Once the page hands over its content, the write waits for
        // the save pass, and the save pass waits for any command in progress.
        using var timeoutCancellation = new CancellationTokenSource();
        var timeoutTask = Task.Delay(RequestTimeout, _timeProvider, timeoutCancellation.Token);
        var completedTask = await Task.WhenAny(answerTask, request.ContentReceived, timeoutTask);
        timeoutCancellation.Cancel();

        // A save can complete before the page answers its request. If the document then closes, the request fails with
        // nothing awaiting it.
        AbandonedTaskObserver.Observe(answerTask);

        if (completedTask == timeoutTask)
        {
            return Result.Fail(
                $"The editor did not answer the save request within {RequestTimeout.TotalSeconds} seconds");
        }

        // The save completes once the content is written, so a page that answers late does not hold it up.
        var writeTask = request.WriteTask;
        if (writeTask is not null)
        {
            var writeResult = await writeTask;
            if (writeResult.IsFailure)
            {
                return Result.Fail("Failed to write the editor's content")
                    .WithErrors(writeResult);
            }

            return WorkspaceItemSaveOutcome.Saved;
        }

        RequestSaveResult answer;
        try
        {
            answer = await answerTask;
        }
        catch (Exception exception)
        {
            return Result.Fail("The editor failed to save")
                .WithException(exception);
        }

        if (answer?.Ready == false)
        {
            return WorkspaceItemSaveOutcome.NotReady;
        }

        return Result.Fail(
            "The editor answered the save request without saving or saying it is not ready");
    }

    private async Task<Result> WriteAsync(string content, long changeCount)
    {
        try
        {
            return await _callbacks.WriteContent(content, changeCount);
        }
        catch (Exception exception)
        {
            return Result.Fail("An exception occurred while writing the editor's content")
                .WithException(exception);
        }
    }

    private sealed class SaveRequest
    {
        private readonly TaskCompletionSource _contentReceived = new(TaskCreationOptions.RunContinuationsAsynchronously);

        // The document's change count when the request was sent.
        public long ChangeCount { get; init; }

        // Set when the document reloads from its file while the request is in progress.
        public bool IsDiscarded { get; set; }

        // The write of the content that answers the request.
        public Task<Result>? WriteTask { get; private set; }

        // Completes once the page hands over content that answers the request.
        public Task ContentReceived => _contentReceived.Task;

        public void SetWriteTask(Task<Result> writeTask)
        {
            WriteTask = writeTask;
            _contentReceived.TrySetResult();
        }
    }

    private sealed record ReceivedContent(
        string Content,
        long ChangeCount,
        IReadOnlyList<TaskCompletionSource<Result>> Completions);
}
