namespace Celbridge.Host;

/// <summary>
/// The icon on a document's tab. Name is the prefixed icon name, for example "bs-boxes". LightColor and DarkColor
/// are the tab's CSS hex colors for the icon in the light and dark themes.
/// </summary>
public record DocumentIcon(string Name, string LightColor, string DarkColor);

/// <summary>
/// Metadata about the document being edited. Includes the locale for JS-side localization loading. LanguageServer
/// is the id of the language server that covers the document, and is empty when no server covers the document.
/// Icon is null when the document's tab shows the default file icon.
/// </summary>
public record DocumentMetadata(
    string FilePath,
    string ResourceKey,
    string FileName,
    string Locale,
    string LanguageServer,
    DocumentIcon? Icon);

/// <summary>
/// A range in an editor's text. Lines and columns count from 1.
/// </summary>
public record EditorRange(int StartLineNumber, int StartColumn, int EndLineNumber, int EndColumn);

/// <summary>
/// One edit to an editor's text: the range to replace and the new text.
/// </summary>
public record EditorTextEdit(EditorRange Range, string Text);

/// <summary>
/// Parameters of the editor/applyEdits request.
/// </summary>
public record ApplyEditsParams(IReadOnlyList<EditorTextEdit> Edits);

/// <summary>
/// Result of the document/initialize request.
/// </summary>
public record InitializeResult(string Content, DocumentMetadata Metadata);

/// <summary>
/// The host capability context for a custom editor: the package's secrets and its options.
/// </summary>
public record CelbridgeContext(
    IReadOnlyDictionary<string, string> Secrets,
    IReadOnlyDictionary<string, string> Options);

/// <summary>
/// Result of the document/load request.
/// Content is text for text documents or base64-encoded for binary documents.
/// </summary>
public record LoadResult(string Content, DocumentMetadata Metadata);

/// <summary>
/// Result of the document/save request.
/// </summary>
public record SaveResult(bool Success, string? Error = null);

/// <summary>
/// Parameters of the document/requestSave request.
/// </summary>
public record RequestSaveParams(SaveRequestReason Reason);

/// <summary>
/// The page's answer to the document/requestSave request. Ready is false when the editor said it is not ready to
/// save yet.
/// </summary>
public record RequestSaveResult(bool Ready);

/// <summary>
/// Result of the dialog/pickImage request.
/// </summary>
public record PickImageResult(string? Path);

/// <summary>
/// Result of the dialog/pickFile request.
/// </summary>
public record PickFileResult(string? Path);

/// <summary>
/// Result of the dialog/pickResource request: the chosen resource key, or null when the user cancelled.
/// </summary>
public record PickResourceResult(string? Resource);

/// <summary>
/// Result of the dialog/pickIcon request.
/// </summary>
public record PickIconResult(string? IconName);

/// <summary>
/// Result of the dialog/showAlert request.
/// </summary>
public record ShowAlertResult();

/// <summary>
/// Result of the dialog/showNotification request.
/// </summary>
public record ShowNotificationResult();

/// <summary>
/// Result of the document/writeReport request, carrying the resource key the written report opens by.
/// </summary>
public record WriteReportResult(string Resource);

/// <summary>
/// Result of the document/setPip request.
/// </summary>
public record SetPipResult();

/// <summary>
/// Result of the document/clearPip request.
/// </summary>
public record ClearPipResult();

/// <summary>
/// Result of the document/watchFiles request.
/// </summary>
public record WatchFilesResult();

/// <summary>
/// Result of the document/unwatchFiles request.
/// </summary>
public record UnwatchFilesResult();

/// <summary>
/// One change in a document/filesChanged notification. The resource is a key in the canonical "root:path" form. The
/// state says what is at the key when the change is delivered: "file", "folder" or "absent".
/// </summary>
public record WatchedFileChange(string Resource, string State);
