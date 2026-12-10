using Celbridge.Packages;
using Celbridge.Workspace;

namespace Celbridge.Documents.ViewModels;

/// <summary>
/// View model for custom editors.
/// Provides text file I/O, file-change monitoring, path resolution, and template content
/// for custom editors.
/// </summary>
public partial class CustomDocumentViewModel : DocumentViewModel
{
    // The characters that end a link's path and begin its query or fragment.
    private static readonly char[] QueryAndFragmentMarkers =
    [
        '?',
        '#'
    ];

    private readonly IWorkspaceWrapper _workspaceWrapper;
    private readonly IRootHandlerRegistry _rootHandlerRegistry;
    private readonly ILocalFileSystem _fileSystem;
    private readonly IReadOnlyList<IDocumentContentProvider> _contentProviders;

    /// <summary>
    /// The editor contribution this view model serves.
    /// Set by the view after construction.
    /// </summary>
    public EditorContribution? Contribution { get; set; }

    public CustomDocumentViewModel(
        IWorkspaceWrapper workspaceWrapper,
        ILocalFileSystem fileSystem,
        IEnumerable<IDocumentContentProvider> contentProviders)
    {
        _workspaceWrapper = workspaceWrapper;
        _rootHandlerRegistry = workspaceWrapper.WorkspaceService.ResourceService.RootHandlers;
        _fileSystem = fileSystem;
        _contentProviders = contentProviders.ToList().AsReadOnly();

        EnableFileChangeMonitoring();
    }

    /// <summary>
    /// Whether this contribution handles binary file content.
    /// </summary>
    private bool IsBinary => Contribution?.Binary ?? false;

    /// <summary>
    /// Whether this contribution sources its content outside the file bytes.
    /// When true, the host returns generated content from a matching IDocumentContentProvider,
    /// or an empty string if no provider matches (the editor's JS is expected to fetch its own data).
    /// </summary>
    private bool IsExternalContent => Contribution?.ExternalContent ?? false;

    /// <summary>
    /// Loads content from the file.
    /// For external-content documents, returns generated content from a matching IDocumentContentProvider,
    /// or an empty string when no provider matches.
    /// For binary documents, returns base64-encoded content.
    /// For text documents, returns the raw text.
    /// Returns template content for empty or missing files when the manifest declares a default template.
    /// Returns empty string if no template is available.
    /// </summary>
    public async Task<string> LoadTextContentAsync()
    {
        // The tracking info is recorded before the file is read, so a change that lands during the read still
        // differs from the record.
        if (IsExternalContent)
        {
            var provider = FindContentProvider();
            if (provider is not null)
            {
                await UpdateFileTrackingInfoAsync();

                var generateResult = await provider.LoadContentAsync(FileResource);
                if (generateResult.IsSuccess)
                {
                    return generateResult.Value;
                }
            }

            return string.Empty;
        }

        var resourceFileSystem = _workspaceWrapper.WorkspaceService.ResourceService.FileSystem;
        var infoResult = await resourceFileSystem.GetInfoAsync(FileResource);
        if (infoResult.IsFailure
            || infoResult.Value.Kind != StorageItemKind.File)
        {
            return await GetDefaultTemplateContentAsync();
        }

        await UpdateFileTrackingInfoAsync();

        if (IsBinary)
        {
            var bytesResult = await resourceFileSystem.ReadAllBytesAsync(FileResource);
            if (bytesResult.IsFailure)
            {
                return await GetDefaultTemplateContentAsync();
            }
            var bytes = bytesResult.Value;
            if (bytes.Length == 0)
            {
                return await GetDefaultTemplateContentAsync();
            }

            return Convert.ToBase64String(bytes);
        }

        var textResult = await resourceFileSystem.ReadAllTextAsync(FileResource);
        if (textResult.IsFailure)
        {
            return await GetDefaultTemplateContentAsync();
        }
        var content = textResult.Value;

        if (string.IsNullOrEmpty(content))
        {
            return await GetDefaultTemplateContentAsync();
        }

        return content;
    }

    private IDocumentContentProvider? FindContentProvider()
    {
        foreach (var provider in _contentProviders)
        {
            if (provider.CanHandle(FileResource))
            {
                return provider;
            }
        }

        return null;
    }

    /// <summary>
    /// Saves content to the file.
    /// External-content editors are read-only views over derived data and ignore save requests.
    /// For binary documents, decodes base64 content and writes raw bytes.
    /// For text documents, writes the content as text.
    /// </summary>
    public async Task<Result> SaveTextContentAsync(string content)
    {
        if (IsExternalContent)
        {
            await Task.CompletedTask;
            return Result.Ok();
        }

        if (IsBinary)
        {
            return await SaveBinaryToFileAsync(content);
        }

        return await SaveTextToFileAsync(content);
    }

    /// <summary>
    /// Called after a successful save, with the latest change count included in the saved content. Clears the
    /// unsaved changes unless the document changed after that count.
    /// </summary>
    public void OnSaveCompleted(long savedChangeCount)
    {
        if (ChangeCount != savedChangeCount)
        {
            return;
        }

        HasUnsavedChanges = false;
        SaveTimer = 0;
    }

    /// <summary>
    /// Gets the base path (folder) of the current document for resolving relative paths.
    /// Returns an empty string if the document is at the project root.
    /// </summary>
    public string GetDocumentBasePath()
    {
        return FileResource.GetParent().Path;
    }

    /// <summary>
    /// Converts an absolute resource key to a path relative to the current document.
    /// </summary>
    public string GetRelativePathFromResourceKey(string resourceKey)
    {
        if (string.IsNullOrEmpty(resourceKey))
        {
            return string.Empty;
        }

        var documentBasePath = GetDocumentBasePath();
        if (string.IsNullOrEmpty(documentBasePath))
        {
            return resourceKey;
        }

        var documentSegments = documentBasePath.Split('/');
        var targetSegments = resourceKey.Split('/');

        // Find common prefix length
        var commonLength = 0;
        var minLength = Math.Min(documentSegments.Length, targetSegments.Length);
        for (var i = 0; i < minLength; i++)
        {
            if (documentSegments[i] == targetSegments[i])
            {
                commonLength++;
            }
            else
            {
                break;
            }
        }

        // Build relative path: go up for remaining document segments, then down to target
        var upCount = documentSegments.Length - commonLength;
        var relativeParts = new List<string>();

        for (var i = 0; i < upCount; i++)
        {
            relativeParts.Add("..");
        }

        for (var i = commonLength; i < targetSegments.Length; i++)
        {
            relativeParts.Add(targetSegments[i]);
        }

        return string.Join("/", relativeParts);
    }

    /// <summary>
    /// Resolves a path to an absolute resource key in the document's own root.
    /// Paths starting with '/' are resolved from the top of that root, such as the project folder.
    /// All other paths are resolved relative to the current document's folder.
    /// The resource is not checked to exist. Fails when the path leads out of the root.
    /// </summary>
    public Result<ResourceKey> ResolveResourcePath(string path)
    {
        string fullPath;

        if (path.StartsWith('/'))
        {
            fullPath = path.Substring(1);
        }
        else
        {
            var documentBasePath = GetDocumentBasePath();
            fullPath = string.IsNullOrEmpty(documentBasePath)
                ? path
                : $"{documentBasePath}/{path}";
        }

        var normalizedPath = NormalizeResourcePath(fullPath);
        if (string.IsNullOrEmpty(normalizedPath) ||
            !ResourceKey.TryCreate($"{FileResource.Root}:{normalizedPath}", out var resourceKey))
        {
            return Result<ResourceKey>.Fail($"Invalid resource key derived from path: {normalizedPath}");
        }

        return Result<ResourceKey>.Ok(resourceKey);
    }

    /// <summary>
    /// Determines the action to take for a clicked link.
    /// Returns the resolved resource key for internal links, or ResourceKey.Empty for external URLs.
    /// An internal link's query and fragment are ignored and its path is percent-decoded. It is not checked to
    /// exist, so a broken link can still be reported by its path.
    /// </summary>
    public Result<ResourceKey> ResolveLinkTarget(string href)
    {
        if (string.IsNullOrEmpty(href))
        {
            return Result<ResourceKey>.Ok(ResourceKey.Empty);
        }

        // An external address returns empty, so the system opens it: a web address in the browser and a mail
        // address in the mail app.
        if (Uri.TryCreate(href, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp ||
             uri.Scheme == Uri.UriSchemeHttps ||
             uri.Scheme == Uri.UriSchemeMailto))
        {
            return Result<ResourceKey>.Ok(ResourceKey.Empty);
        }

        var linkPath = href;
        var pathEnd = href.IndexOfAny(QueryAndFragmentMarkers);
        if (pathEnd >= 0)
        {
            linkPath = href.Substring(0, pathEnd);
        }

        // A link that is only a query or fragment refers to the current document.
        if (linkPath.Length == 0)
        {
            return Result<ResourceKey>.Ok(FileResource);
        }

        var decodedPath = Uri.UnescapeDataString(linkPath);

        // Internal link - resolve to resource key
        var resolveResult = ResolveResourcePath(decodedPath);
        if (resolveResult.IsFailure)
        {
            return Result<ResourceKey>.Fail(resolveResult.DiagnosticReport);
        }

        return Result<ResourceKey>.Ok(resolveResult.Value);
    }

    /// <summary>
    /// Reads the default template content from the manifest's template file.
    /// Returns empty string if no default template is declared or the file cannot be read.
    /// Routes through IResourceFileSystem when the template path lies under a resource root. A package
    /// installed outside the project folder is read directly.
    /// </summary>
    private async Task<string> GetDefaultTemplateContentAsync()
    {
        if (Contribution is null)
        {
            return string.Empty;
        }

        var defaultTemplate = Contribution.Templates
            .FirstOrDefault(t => t.Default);

        if (defaultTemplate is null)
        {
            return string.Empty;
        }

        var templatePath = Path.Combine(Contribution.Package.PackageFolder, defaultTemplate.TemplateFile);

        var keyResult = _rootHandlerRegistry.GetResourceKey(templatePath);
        if (keyResult.IsSuccess)
        {
            var resourceFileSystem = _workspaceWrapper.WorkspaceService.ResourceService.FileSystem;
            var textResult = await resourceFileSystem.ReadAllTextAsync(keyResult.Value);
            return textResult.IsSuccess ? textResult.Value : string.Empty;
        }

        // Template lives outside the project tree (bundled with the app's
        // packages). Treat as embedded resource.
        var infoResult = await _fileSystem.GetInfoAsync(templatePath);
        if (infoResult.IsFailure
            || infoResult.Value.Kind != StorageItemKind.File)
        {
            return string.Empty;
        }

        var readResult = await _fileSystem.ReadAllTextAsync(templatePath);
        return readResult.IsSuccess ? readResult.Value : string.Empty;
    }

    /// <summary>
    /// Normalizes a path by resolving '..' and '.' segments.
    /// A '..' with no folder left to leave is kept, so a path that leads out of the root still does.
    /// </summary>
    private static string NormalizeResourcePath(string path)
    {
        var segments = path.Split('/');
        var stack = new Stack<string>();
        foreach (var segment in segments)
        {
            if (segment == "..")
            {
                if (stack.Count > 0 && stack.Peek() != "..")
                {
                    stack.Pop();
                }
                else
                {
                    stack.Push(segment);
                }
            }
            else if (segment != "." && !string.IsNullOrEmpty(segment))
            {
                stack.Push(segment);
            }
        }
        return string.Join("/", stack.Reverse());
    }
}
