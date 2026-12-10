using Celbridge.Logging;

namespace Celbridge.WorkspaceUI.Services;

/// <summary>
/// Where a workspace item stands with writing its content to its file resource.
/// </summary>
internal enum SaveState
{
    /// <summary>
    /// The item holds no content that has yet to be written.
    /// </summary>
    Saved,

    /// <summary>
    /// The item holds content that is waiting for its save timer to come due.
    /// </summary>
    Pending,

    /// <summary>
    /// The item's last write failed, or the item's editor has not been ready to save for longer than the report
    /// delay. The item waits to be saved again.
    /// </summary>
    Retrying,
}

/// <summary>
/// Flushes the workspace items that are due to be saved. A save pass never waits for an editor. It starts each save,
/// and checks on the saves still in progress at the next pass.
/// </summary>
public class WorkspaceItemSaver
{
    private readonly ILogger<WorkspaceItemSaver> _logger;
    private readonly IMessengerService _messengerService;
    private readonly SaveRetryTracker _retries;

    // The auto-saves still in progress, by resource.
    private readonly Dictionary<ResourceKey, SaveInProgress> _savesInProgress = new();

    // How long each resource's editor has gone on saying it is not ready to save, in seconds.
    private readonly Dictionary<ResourceKey, double> _notReadyDurations = new();

    // The resources logged as not ready for longer than the report delay, so each is logged once.
    private readonly HashSet<ResourceKey> _loggedNotReadyResources = new();

    // The resources reported to the user as failing, as of the last save pass.
    private readonly HashSet<ResourceKey> _reportedResources = new();

    public WorkspaceItemSaver(
        ILogger<WorkspaceItemSaver> logger,
        IMessengerService messengerService,
        SaveRetryTracker retries)
    {
        _logger = logger;
        _messengerService = messengerService;
        _retries = retries;
    }

    /// <summary>
    /// Every resource whose last write failed and is waiting to be attempted again.
    /// </summary>
    public IReadOnlyList<ResourceKey> GetRetryingResources()
    {
        return _reportedResources.ToList();
    }

    /// <summary>
    /// Writes every item that still holds unsaved changes, allowing each one the timeout in seconds to
    /// write. An item that has not written by then is abandoned and its unsaved content is lost.
    /// </summary>
    public async Task FlushModifiedItemsAsync(IReadOnlyList<IWorkspaceItem> items, double timeout)
    {
        foreach (var item in items)
        {
            if (!item.HasUnsavedChanges)
            {
                continue;
            }

            var saveTask = SaveItemAsync(item, WorkspaceItemSaveReason.Close);
            var timeoutTask = Task.Delay(TimeSpan.FromSeconds(timeout));
            var completedTask = await Task.WhenAny(saveTask, timeoutTask);

            if (completedTask != saveTask)
            {
                _logger.LogError($"Workspace item did not write within {timeout}s, so its unsaved content was discarded: '{item.FileResource}'");
                continue;
            }

            var saveResult = await saveTask;
            if (saveResult.IsFailure)
            {
                _logger.LogError($"Failed to write unsaved content, so it was discarded: '{item.FileResource}'. {saveResult.DiagnosticReport}");
                continue;
            }

            var saveOutcome = saveResult.Value;
            if (saveOutcome == WorkspaceItemSaveOutcome.NotReady)
            {
                _logger.LogError($"The editor was not ready to save, so its unsaved content was discarded: '{item.FileResource}'");
            }
        }
    }

    /// <summary>
    /// Ticks each item's save timer and starts a save of each item that is due. Reports the items still waiting to be
    /// written, and those that cannot be. Writes any content waiting from each item's editor. A failed write is
    /// reported once and its retries back off. An editor that is not ready to save is asked again each time the
    /// item comes due. The item is reported once its editor has stayed not ready for longer than the report delay.
    /// Delta time is the time since this method was last called.
    /// </summary>
    public async Task<Result> SaveModifiedItemsAsync(
        IReadOnlyList<IWorkspaceItem> items,
        double deltaTime)
    {
        _retries.UpdateTimers(deltaTime);
        UpdateNotReadyDurations(deltaTime);

        int savedCount = 0;
        int pendingSaveCount = 0;

        foreach (var item in items)
        {
            var resource = item.FileResource;

            await WriteReceivedContentAsync(item);

            DropSaveOfClosedView(item);

            if (_savesInProgress.TryGetValue(resource, out var saveInProgress))
            {
                if (!saveInProgress.Task.IsCompleted)
                {
                    pendingSaveCount++;
                    continue;
                }

                _savesInProgress.Remove(resource);

                var finishedSaveResult = await saveInProgress.Task;
                if (HandleSaveResult(item, finishedSaveResult))
                {
                    savedCount++;
                }

                if (GetSaveState(item) == SaveState.Pending)
                {
                    pendingSaveCount++;
                }

                continue;
            }

            var saveState = GetSaveState(item);
            if (saveState == SaveState.Saved)
            {
                ForgetSaveState(resource);
                continue;
            }

            var updateResult = item.UpdateSaveTimer(deltaTime);
            Guard.IsTrue(updateResult.IsSuccess); // Should never fail

            var shouldSave = updateResult.Value;
            if (!shouldSave)
            {
                if (saveState == SaveState.Pending)
                {
                    pendingSaveCount++;
                }

                continue;
            }

            if (_retries.IsWaiting(resource))
            {
                continue;
            }

            var saveTask = SaveItemAsync(item, WorkspaceItemSaveReason.AutoSave);
            if (!saveTask.IsCompleted)
            {
                _savesInProgress[resource] = new SaveInProgress(item, saveTask);
                pendingSaveCount++;
                continue;
            }

            var saveResult = await saveTask;
            if (HandleSaveResult(item, saveResult))
            {
                savedCount++;
            }

            // An editor that is not ready yet still has changes waiting to be written.
            if (GetSaveState(item) == SaveState.Pending)
            {
                pendingSaveCount++;
            }
        }

        DropStateForClosedItems(items);

        var pendingSaveMessage = new PendingSaveCountMessage(pendingSaveCount);
        _messengerService.Send(pendingSaveMessage);

        var newlyReportedResources = UpdateReportedResources(items);

        if (savedCount > 0)
        {
            _logger.LogDebug($"Saved {savedCount} modified workspace items");
        }

        if (newlyReportedResources.Count == 0)
        {
            return Result.Ok();
        }

        var resourceNames = newlyReportedResources.Select(resource => $"'{resource}'");

        return Result.Fail($"Failed to save the following workspace items: {string.Join(", ", resourceNames)}");
    }

    // Records how a save ended, and returns true when the item's content was written. A failure backs off, and is
    // logged only when its reason changes. A file that goes on failing then logs once per reason.
    private bool HandleSaveResult(IWorkspaceItem item, Result<WorkspaceItemSaveOutcome> saveResult)
    {
        var resource = item.FileResource;

        if (saveResult.IsFailure)
        {
            ForgetNotReady(resource);

            var reasonChanged = _retries.Schedule(resource, saveResult.MessageChain);

            if (item.WritableState != WritableState.Writable)
            {
                _logger.LogDebug($"Skipped save for non-writable workspace item: '{resource}'");
                return false;
            }

            if (reasonChanged)
            {
                _logger.LogError($"Failed to save workspace item '{resource}'. {saveResult.MessageChain}");
            }

            return false;
        }

        _retries.Forget(resource);

        var saveOutcome = saveResult.Value;
        if (saveOutcome == WorkspaceItemSaveOutcome.NotReady)
        {
            _notReadyDurations.TryAdd(resource, 0);

            if (IsNotReadyTooLong(resource)
                && _loggedNotReadyResources.Add(resource))
            {
                _logger.LogWarning($"The editor of workspace item '{resource}' has not been ready to save for {SaveConstants.NotReadyReportDelay} seconds");
            }

            return false;
        }

        ForgetNotReady(resource);

        return true;
    }

    // A resource can close and open again in a new view between two passes. The old view's save then belongs to a
    // closed item, so the pass forgets it.
    private void DropSaveOfClosedView(IWorkspaceItem item)
    {
        if (_savesInProgress.TryGetValue(item.FileResource, out var saveInProgress)
            && !ReferenceEquals(saveInProgress.Item, item))
        {
            _savesInProgress.Remove(item.FileResource);
        }
    }

    private void UpdateNotReadyDurations(double deltaTime)
    {
        foreach (var resource in _notReadyDurations.Keys.ToList())
        {
            _notReadyDurations[resource] += deltaTime;
        }
    }

    private bool IsNotReadyTooLong(ResourceKey resource)
    {
        return _notReadyDurations.TryGetValue(resource, out var duration)
            && duration >= SaveConstants.NotReadyReportDelay;
    }

    private void ForgetNotReady(ResourceKey resource)
    {
        _notReadyDurations.Remove(resource);
        _loggedNotReadyResources.Remove(resource);
    }

    private void ForgetSaveState(ResourceKey resource)
    {
        _retries.Forget(resource);
        ForgetNotReady(resource);
    }

    // Where the item stands with writing. A resource waiting to be written again is Retrying rather than
    // Pending, so the two never count the same item.
    private SaveState GetSaveState(IWorkspaceItem item)
    {
        if (!item.HasUnsavedChanges)
        {
            return SaveState.Saved;
        }

        if (_retries.IsRetrying(item.FileResource)
            || IsNotReadyTooLong(item.FileResource))
        {
            return SaveState.Retrying;
        }

        return SaveState.Pending;
    }

    // Saves the item, turning an exception into a failed result so one editor cannot stop the save pass.
    private async Task<Result<WorkspaceItemSaveOutcome>> SaveItemAsync(IWorkspaceItem item, WorkspaceItemSaveReason reason)
    {
        try
        {
            return await item.SaveAsync(reason);
        }
        catch (Exception exception)
        {
            return Result.Fail($"An exception occurred while saving workspace item: '{item.FileResource}'")
                .WithException(exception);
        }
    }

    // Writes any content waiting from the item's editor. A failed write fails the save in progress, and that save
    // reports the failure.
    private async Task WriteReceivedContentAsync(IWorkspaceItem item)
    {
        try
        {
            await item.WriteReceivedContentAsync();
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, $"An exception occurred while writing the content of workspace item: '{item.FileResource}'");
        }
    }

    // Sends the reported resources whenever that set gains or loses one, and returns the resources that
    // have just started being reported.
    private List<ResourceKey> UpdateReportedResources(IReadOnlyList<IWorkspaceItem> items)
    {
        var reportedResources = CollectReportedResources(items);
        if (_reportedResources.SetEquals(reportedResources))
        {
            return new List<ResourceKey>();
        }

        var newlyReportedResources = reportedResources
            .Where(resource => !_reportedResources.Contains(resource))
            .ToList();

        _reportedResources.Clear();
        _reportedResources.UnionWith(reportedResources);

        var retriesChangedMessage = new WorkspaceItemSaveRetriesChangedMessage(reportedResources);
        _messengerService.Send(retriesChangedMessage);

        return newlyReportedResources;
    }

    private List<ResourceKey> CollectReportedResources(IReadOnlyList<IWorkspaceItem> items)
    {
        var reportedResources = new List<ResourceKey>();

        foreach (var item in items)
        {
            // A non-writable item failing to save is expected, and its editor already shows it as
            // read-only, so it backs off without being reported.
            var isFailing = _retries.IsRetrying(item.FileResource)
                || IsNotReadyTooLong(item.FileResource);

            if (isFailing
                && item.WritableState == WritableState.Writable)
            {
                reportedResources.Add(item.FileResource);
            }
        }

        return reportedResources;
    }

    // Forgets the resources that are no longer open, so one that fails again after being reopened is
    // reported again.
    private void DropStateForClosedItems(IReadOnlyList<IWorkspaceItem> openItems)
    {
        var openResources = new HashSet<ResourceKey>();
        foreach (var item in openItems)
        {
            openResources.Add(item.FileResource);
        }

        _retries.ForgetAllExcept(openResources);

        var closedResources = _savesInProgress.Keys
            .Concat(_notReadyDurations.Keys)
            .Where(resource => !openResources.Contains(resource))
            .ToList();

        foreach (var resource in closedResources)
        {
            _savesInProgress.Remove(resource);
            ForgetNotReady(resource);
        }
    }

    // An auto-save in progress, with the view that started it.
    private sealed record SaveInProgress(IWorkspaceItem Item, Task<Result<WorkspaceItemSaveOutcome>> Task);
}
