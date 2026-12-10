using System.Text;
using Celbridge.Logging;
using Celbridge.Messaging;
using Celbridge.Workspace;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Celbridge.Documents.ViewModels;

public abstract partial class DocumentViewModel : ObservableObject
{
    private IMessengerService? _messengerService;
    private ILogger<DocumentViewModel>? _logger;

    // Follows the changes to the file once monitoring is enabled. A new key gets a new subscription.
    private bool _isFileChangeMonitoringEnabled;
    private IResourceKeySubscription? _fileSubscription;

    [ObservableProperty]
    private ResourceKey _fileResource = string.Empty;

    [ObservableProperty]
    private string _filePath = string.Empty;

    [ObservableProperty]
    private bool _hasUnsavedChanges = false;

    [ObservableProperty]
    private double _saveTimer;

    // Event to notify the view that the document should be reloaded
    public event EventHandler? ReloadRequested;

    // Track the size and modified-time of the last saved file so that the
    // watcher's own event for our save hash-matches the cache and short-circuits.
    // mtime + size is cheap (one stat per check) and adequate for distinguishing
    // self-events from genuine external writes; previous hash-based tracking
    // read and SHA256'd the whole file on every watcher event.
    private long _lastSavedFileSize;
    private DateTime? _lastSavedFileMtime;

    // Set while a save writes the file and records its size and mtime. The watcher can report the save's own
    // write during that window. A change reported then is checked once the record is current.
    private bool _isSaving;
    private bool _hasChangeDuringSave;

    /// <summary>
    /// Counts the changes reported to OnDataChanged. A completed save compares counts to tell whether the document
    /// changed after the content it wrote.
    /// </summary>
    public long ChangeCount { get; private set; }

    /// <summary>
    /// Marks the document as having unsaved changes and resets the save timer.
    /// </summary>
    public virtual void OnDataChanged()
    {
        ChangeCount++;
        HasUnsavedChanges = true;
        SaveTimer = SaveConstants.SaveDelay;
    }

    /// <summary>
    /// Updates the save timer and returns true when the timer expires and a save should occur.
    /// </summary>
    public Result<bool> UpdateSaveTimer(double deltaTime)
    {
        if (!HasUnsavedChanges)
        {
            return Result<bool>.Fail($"Document does not have unsaved changes: {FileResource}");
        }

        SaveTimer -= deltaTime;
        if (SaveTimer > 0)
        {
            return false;
        }

        // Restarted so content that is still unwritten comes due again after another delay.
        SaveTimer = SaveConstants.SaveDelay;

        return true;
    }

    /// <summary>
    /// Raises the ReloadRequested event to notify the view that the document should be reloaded.
    /// </summary>
    protected void RaiseReloadRequested()
    {
        ReloadRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Discards any change waiting to be saved and asks the view to read the file again.
    /// </summary>
    public void RequestReload()
    {
        // The file supersedes any pending or in-flight buffer save. Discarding the queued save lets the reload win.
        SaveTimer = 0;
        HasUnsavedChanges = false;

        RaiseReloadRequested();
    }

    /// <summary>
    /// Enables file-change monitoring for this document. Subscribes to the changes to the file's key, and registers
    /// for DocumentSaveCompletedMessage. Call this in the ViewModel constructor for editors that need external file
    /// change detection.
    /// </summary>
    protected void EnableFileChangeMonitoring()
    {
        Guard.IsTrue(!_isFileChangeMonitoringEnabled, "File change monitoring is already enabled");
        _isFileChangeMonitoringEnabled = true;

        _messengerService = ServiceLocator.AcquireService<IMessengerService>();

        try
        {
            _logger = ServiceLocator.AcquireService<ILogger<DocumentViewModel>>();
        }
        catch
        {
            // Logger may not be available in test environments
        }

        _messengerService.Register<DocumentSaveCompletedMessage>(this, OnDocumentSaveCompleted);

        SubscribeToFileChanges();
    }

    partial void OnFileResourceChanged(ResourceKey value)
    {
        if (_isFileChangeMonitoringEnabled)
        {
            SubscribeToFileChanges();
        }
    }

    // Subscribes for the current key before disposing the old subscription, so no change between the two is missed.
    private void SubscribeToFileChanges()
    {
        var previousSubscription = _fileSubscription;
        _fileSubscription = null;

        if (!FileResource.IsEmpty)
        {
            var handlers = new ResourceChangeHandlers(OnFileChanges, OnFileResync);
            var subscribeResult = GetResourceMonitor().SubscribeToResources([FileResource], handlers);
            if (subscribeResult.IsSuccess)
            {
                _fileSubscription = subscribeResult.Value;
            }
            else
            {
                _logger?.LogWarning(subscribeResult, $"Failed to follow the changes to '{FileResource}'");
            }
        }

        previousSubscription?.Dispose();
    }

    // The document tab handles a change that finds the file absent.
    private void OnFileChanges(ResourceChangeBatch batch)
    {
        if (batch.Changes.Any(change => change.State == ResourceItemState.File))
        {
            OnFileChanged();
        }
    }

    // The lost events may have included a change to the file, so the file gets the same check as for a change.
    private void OnFileResync(ResourceResync resync)
    {
        OnFileChanged();
    }

    private async void OnFileChanged()
    {
        if (_isSaving)
        {
            _hasChangeDuringSave = true;
            return;
        }

        await CheckForExternalChangeAsync();
    }

    private async Task CheckForExternalChangeAsync()
    {
        // Self-events from our own writes match the cached size + mtime and are
        // ignored. Genuine external changes differ and proceed.
        if (await IsFileChangedExternallyAsync())
        {
            _logger?.LogDebug($"External change detected for '{FileResource}', requesting reload");
            RequestReload();
        }
    }

    private async void OnDocumentSaveCompleted(object recipient, DocumentSaveCompletedMessage message)
    {
        if (message.DocumentResource == FileResource)
        {
            await UpdateFileTrackingInfoAsync();
        }
    }

    /// <summary>
    /// Loads text content from the file at FilePath.
    /// Updates file tracking info before the read.
    /// </summary>
    protected async Task<Result<string>> LoadTextFromFileAsync()
    {
        // Recorded before the read, so a change that lands during the read still differs from the record.
        await UpdateFileTrackingInfoAsync();

        var resourceFileSystem = GetFileSystem();
        var readResult = await resourceFileSystem.ReadAllTextAsync(FileResource);
        if (readResult.IsFailure)
        {
            return Result<string>.Fail($"Failed to load file: '{FilePath}'")
                .WithErrors(readResult);
        }

        return readResult.Value;
    }

    /// <summary>
    /// Saves text content as UTF-8 (no BOM) to the file at FilePath.
    /// Callers are responsible for clearing HasUnsavedChanges once the write has succeeded.
    /// </summary>
    protected async Task<Result> SaveTextToFileAsync(string text)
    {
        var intendedBytes = Encoding.UTF8.GetBytes(text);
        return await SaveBytesToFileAsync(intendedBytes);
    }

    /// <summary>
    /// Decodes base64 content and saves the raw bytes to the file at FilePath.
    /// Callers are responsible for clearing HasUnsavedChanges once the write has succeeded.
    /// Returns failure if the content is not valid base64.
    /// </summary>
    protected async Task<Result> SaveBinaryToFileAsync(string base64Content)
    {
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(base64Content);
        }
        catch (FormatException)
        {
            return Result.Fail($"Invalid base64 content when saving binary file: '{FilePath}'");
        }

        return await SaveBytesToFileAsync(bytes);
    }

    /// <summary>
    /// Routes the save through IResourceFileSystem and raises ReloadRequested
    /// when external interleaving is detected either before the write
    /// (pre-write size/mtime check) or after (post-write size mismatch against
    /// the bytes we wrote). Updates file tracking info on a successful write.
    /// </summary>
    private async Task<Result> SaveBytesToFileAsync(byte[] bytes)
    {
        if (await TryDetectPreWriteExternalChangeAsync())
        {
            return Result.Ok();
        }

        _isSaving = true;
        try
        {
            return await WriteAndRecordAsync(bytes);
        }
        finally
        {
            _isSaving = false;

            // Checked even when the write throws, so every change reported during the save gets its check.
            if (_hasChangeDuringSave)
            {
                _hasChangeDuringSave = false;
                await CheckForExternalChangeAsync();
            }
        }
    }

    private async Task<Result> WriteAndRecordAsync(byte[] bytes)
    {
        var resourceFileSystem = GetFileSystem();
        var writeResult = await resourceFileSystem.WriteAllBytesAsync(FileResource, bytes);
        if (writeResult.IsFailure)
        {
            return writeResult;
        }

        await UpdateFileTrackingInfoAsync();

        // Post-write interleave check: if the on-disk size disagrees with what
        // we wrote, an external writer slipped in between WriteAllBytesAsync
        // returning and our cache refresh. An interleaved write of the same size
        // is not detected.
        if (_lastSavedFileSize != bytes.Length)
        {
            _logger?.LogDebug($"External write interleaved with save for '{FileResource}', requesting reload");
            RaiseReloadRequested();
        }

        return Result.Ok();
    }

    /// <summary>
    /// Reads the current disk size + mtime and compares to the last-tracked
    /// save. If the disk has drifted, discards any buffered changes, aligns
    /// tracking with the current disk state (so the upcoming watcher event
    /// filters as a self-event), raises ReloadRequested, and returns true.
    /// Returns false if no drift is detected, if there is no prior tracking
    /// info to compare against, or if the disk probe fails (the caller falls
    /// through to the write attempt, whose retry loop handles transient IO
    /// errors).
    /// </summary>
    private async Task<bool> TryDetectPreWriteExternalChangeAsync()
    {
        if (_lastSavedFileMtime is null)
        {
            return false;
        }

        var resourceFileSystem = GetFileSystem();
        var infoResult = await resourceFileSystem.GetInfoAsync(FileResource);
        if (infoResult.IsFailure
            || infoResult.Value.Kind != StorageItemKind.File)
        {
            _logger?.LogDebug($"Pre-write info probe failed for '{FilePath}', proceeding to write attempt");
            return false;
        }

        if (infoResult.Value.Size == _lastSavedFileSize
            && infoResult.Value.ModifiedUtc == _lastSavedFileMtime)
        {
            return false;
        }

        SaveTimer = 0;
        HasUnsavedChanges = false;
        await UpdateFileTrackingInfoAsync();

        _logger?.LogDebug($"External write detected before save for '{FileResource}', aborting save and requesting reload");
        RaiseReloadRequested();

        return true;
    }

    /// <summary>
    /// Acquires the resource monitor that the file's subscription goes through.
    /// </summary>
    protected virtual IResourceMonitor GetResourceMonitor()
    {
        var workspaceWrapper = ServiceLocator.AcquireService<IWorkspaceWrapper>();
        return workspaceWrapper.WorkspaceService.ResourceService.Monitor;
    }

    /// <summary>
    /// Acquires the resource file-system layer. Overridable so tests can
    /// substitute a layer wired to a temp folder without going through the
    /// workspace service hierarchy.
    /// </summary>
    protected virtual IResourceFileSystem GetFileSystem()
    {
        var workspaceWrapper = ServiceLocator.AcquireService<IWorkspaceWrapper>();
        return workspaceWrapper.WorkspaceService.ResourceService.FileSystem;
    }

    /// <summary>
    /// Override this method to perform cleanup when the document is closed.
    /// Always call base.Cleanup() to ensure file-change monitoring is properly unregistered.
    /// </summary>
    public virtual void Cleanup()
    {
        _isFileChangeMonitoringEnabled = false;
        _fileSubscription?.Dispose();
        _fileSubscription = null;

        _messengerService?.UnregisterAll(this);
    }

    /// <summary>
    /// Returns true when the on-disk size or mtime differs from the last-tracked
    /// save. The View's external-reload coalescer calls this between an
    /// in-flight reload and a queued follow-up to skip the follow-up when the
    /// disk content has not actually changed.
    /// </summary>
    public async Task<bool> IsFileChangedExternallyAsync()
    {
        // If we haven't saved yet, any change is considered external.
        if (_lastSavedFileMtime is null)
        {
            return true;
        }

        var resourceFileSystem = GetFileSystem();
        var infoResult = await resourceFileSystem.GetInfoAsync(FileResource);
        if (infoResult.IsFailure
            || infoResult.Value.Kind != StorageItemKind.File)
        {
            return true;
        }

        return infoResult.Value.Size != _lastSavedFileSize
            || infoResult.Value.ModifiedUtc != _lastSavedFileMtime;
    }

    /// <summary>
    /// Reads the current disk size + mtime and caches them as the new tracking
    /// baseline. Called after every save, and before every load or external
    /// reload reads the file, so the next watcher event for the same content
    /// matches the cache and short-circuits.
    /// </summary>
    public virtual async Task UpdateFileTrackingInfoAsync()
    {
        var resourceFileSystem = GetFileSystem();
        var infoResult = await resourceFileSystem.GetInfoAsync(FileResource);
        if (infoResult.IsFailure
            || infoResult.Value.Kind != StorageItemKind.File)
        {
            _lastSavedFileMtime = null;
            _lastSavedFileSize = 0;
            return;
        }

        _lastSavedFileSize = infoResult.Value.Size;
        _lastSavedFileMtime = infoResult.Value.ModifiedUtc;
    }
}
