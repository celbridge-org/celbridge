using System.Text.Json.Serialization;
using StreamJsonRpc;

namespace Celbridge.Host;

/// <summary>
/// Reason values passed with document/contentLoaded notifications so consumers can distinguish
/// the initial content load from subsequent reloads triggered by external file changes. Serialized
/// as a JSON string, with the wire strings declared via JsonStringEnumMemberName.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<ContentLoadedReason>))]
public enum ContentLoadedReason
{
    /// <summary>
    /// Fired once after the initial content load when a document first opens.
    /// </summary>
    [JsonStringEnumMemberName("initial")]
    Initial,

    /// <summary>
    /// Fired each time the editor finishes processing an external file change (setValue plus
    /// any state restoration).
    /// </summary>
    [JsonStringEnumMemberName("external-reload")]
    ExternalReload,
}

/// <summary>
/// Reason values passed with document/requestSave requests. Serialized as a JSON string, with the wire strings
/// declared via JsonStringEnumMemberName.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<SaveRequestReason>))]
public enum SaveRequestReason
{
    /// <summary>
    /// The document's save timer came due after an edit.
    /// </summary>
    [JsonStringEnumMemberName("auto-save")]
    AutoSave,

    /// <summary>
    /// The document is closing, so the editor saves what it can.
    /// </summary>
    [JsonStringEnumMemberName("close")]
    Close,
}

public static class DocumentRpcMethods
{
    public const string CurrentProtocolVersion = "1.0";

    public const string Initialize = "document/initialize";
    public const string Load = "document/load";
    public const string Save = "document/save";
    public const string Changed = "document/changed";
    public const string RequestSave = "document/requestSave";
    public const string ExternalChange = "document/externalChange";
    public const string Renamed = "document/renamed";
    public const string ImportComplete = "document/importComplete";
    public const string ContentLoaded = "document/contentLoaded";
    public const string RequestState = "document/requestState";
    public const string RestoreState = "document/restoreState";
    public const string WriteReport = "document/writeReport";
    public const string SetPip = "document/setPip";
    public const string ClearPip = "document/clearPip";
    public const string WatchFiles = "document/watchFiles";
    public const string UnwatchFiles = "document/unwatchFiles";
    public const string FilesChanged = "document/filesChanged";

    /// <summary>
    /// Validates the protocol version from the WebView client.
    /// Throws LocalRpcException if the version is not supported.
    /// </summary>
    public static void ValidateProtocolVersion(string protocolVersion)
    {
        if (protocolVersion != CurrentProtocolVersion)
        {
            throw new LocalRpcException(
                $"Unsupported protocol version: {protocolVersion}. Expected: {CurrentProtocolVersion}");
        }
    }
}

/// <summary>
/// RPC service interface for document operations and document-related notifications.
/// </summary>
public interface IHostDocument
{
    /// <summary>
    /// Initializes the host connection with the WebView.
    /// Returns the document content, metadata, and localization strings.
    /// </summary>
    [JsonRpcMethod(DocumentRpcMethods.Initialize)]
    Task<InitializeResult> InitializeAsync(string protocolVersion);

    /// <summary>
    /// Loads the document content from the host.
    /// Content is text for text documents or base64-encoded for binary documents.
    /// </summary>
    [JsonRpcMethod(DocumentRpcMethods.Load)]
    Task<LoadResult> LoadAsync();

    /// <summary>
    /// Saves the document content to the host.
    /// Content is text for text documents or base64-encoded for binary documents.
    /// </summary>
    [JsonRpcMethod(DocumentRpcMethods.Save)]
    Task<SaveResult> SaveAsync(string content);

    /// <summary>
    /// Writes a report document into the project's reports folder and returns the resource key it
    /// opens by. The content is a serialized report; the caller owns its id, and the previous report
    /// under that id is rotated into history.
    /// </summary>
    [JsonRpcMethod(DocumentRpcMethods.WriteReport)]
    Task<WriteReportResult> WriteReportAsync(string reportJson);

    /// <summary>
    /// Sets the editor's status pip, replacing any pip before it. The kind names a PipKind, the label is
    /// already localized by the caller, and pulse sets whether the pip pulses.
    /// </summary>
    [JsonRpcMethod(DocumentRpcMethods.SetPip)]
    Task<SetPipResult> SetPipAsync(string kind, string label, bool pulse = false);

    /// <summary>
    /// Clears the editor's status pip.
    /// </summary>
    [JsonRpcMethod(DocumentRpcMethods.ClearPip)]
    Task<ClearPipResult> ClearPipAsync();

    /// <summary>
    /// Starts a watch on a root, under a watch id the page picks. The root is a root key, like "project:". The include
    /// and exclude filters follow the search filters of the file tools. Each batch of changes that the filters match
    /// goes to the page in a document/filesChanged notification with the watch id.
    /// </summary>
    [JsonRpcMethod(DocumentRpcMethods.WatchFiles)]
    Task<WatchFilesResult> WatchFilesAsync(int watchId, string root = "project:", string include = "", string exclude = "");

    /// <summary>
    /// Ends the watch with the watch id. Ending a watch id that has no watch succeeds.
    /// </summary>
    [JsonRpcMethod(DocumentRpcMethods.UnwatchFiles)]
    Task<UnwatchFilesResult> UnwatchFilesAsync(int watchId);

    /// <summary>
    /// Called when the document content has changed in the WebView.
    /// </summary>
    [JsonRpcMethod(DocumentRpcMethods.Changed)]
    void OnDocumentChanged() { }

    /// <summary>
    /// Called when an editor finishes importing binary content, reporting whether the import succeeded and
    /// why it failed. A failed import leaves the editor showing nothing, so the failure must reach the user.
    /// </summary>
    [JsonRpcMethod(DocumentRpcMethods.ImportComplete)]
    void OnImportComplete(bool success, string? error = null) { }

    /// <summary>
    /// Called every time the editor has finished loading (or reloading) content and is ready for edits.
    /// The reason parameter distinguishes the initial load from reloads triggered by external file changes.
    /// </summary>
    [JsonRpcMethod(DocumentRpcMethods.ContentLoaded)]
    void OnContentLoaded(ContentLoadedReason reason = ContentLoadedReason.Initial) { }
}

public static class HostDocumentExtensions
{
    /// <summary>
    /// Asks the WebView to save the current document content. The editor saves by calling document/save, then
    /// answers the request. Callers must impose their own hard timeout, since an editor can fail to answer.
    /// </summary>
    public static Task<RequestSaveResult> RequestSaveAsync(this CelbridgeHost host, SaveRequestReason reason)
        => host.Rpc.InvokeWithParameterObjectAsync<RequestSaveResult>(DocumentRpcMethods.RequestSave, new RequestSaveParams(reason));

    /// <summary>
    /// Notifies the WebView that the document has been externally modified.
    /// preserveViewState tells the editor whether to keep its current view state
    /// across the reload, or to adopt the view state encoded in the on-disk file.
    /// </summary>
    public static Task NotifyExternalChangeAsync(this CelbridgeHost host, bool preserveViewState)
        => host.Rpc.NotifyWithParameterObjectAsync(DocumentRpcMethods.ExternalChange, new { preserveViewState });

    /// <summary>
    /// Tells the WebView the document's new name and path after a rename or a move. The document stays open
    /// in the same editor, which otherwise keeps the name and path it was given when it opened.
    /// </summary>
    public static Task NotifyRenamedAsync(this CelbridgeHost host, DocumentMetadata metadata)
        => host.Rpc.NotifyWithParameterObjectAsync(DocumentRpcMethods.Renamed, new { metadata });

    /// <summary>
    /// Sends the WebView one batch of changes for the watch with the watch id.
    /// </summary>
    public static Task NotifyFilesChangedAsync(this CelbridgeHost host, int watchId, IReadOnlyList<WatchedFileChange> changes)
        => host.Rpc.NotifyWithParameterObjectAsync(DocumentRpcMethods.FilesChanged, new { watchId, changes });

    /// <summary>
    /// Requests the WebView to return its current editor state as an opaque JSON string.
    /// Callers must impose their own hard timeout: StreamJsonRpc cancellation is cooperative (it waits
    /// for the editor to acknowledge), so it cannot unblock a caller when the editor never replies.
    /// </summary>
    public static Task<string?> RequestStateAsync(this CelbridgeHost host)
        => host.Rpc.InvokeAsync<string?>(DocumentRpcMethods.RequestState);

    /// <summary>
    /// Sends previously saved editor state to the WebView for restoration.
    /// Returns when the WebView has acknowledged processing the state.
    /// </summary>
    public static Task RestoreStateAsync(this CelbridgeHost host, string state)
        => host.Rpc.InvokeAsync(DocumentRpcMethods.RestoreState, state);
}
