namespace Celbridge.Packages.Helpers;

/// <summary>
/// Stands in for the host catalog when a caller supplies none, so a manifest that claims catalog
/// extensions loads with none rather than failing.
/// </summary>
internal sealed class EmptyFileTypeCatalog : IFileTypeCatalog
{
    public static readonly EmptyFileTypeCatalog Instance = new();

    public Task LoadAsync() => Task.CompletedTask;
    public bool IsBinaryExtension(string extension) => false;
    public string GetLanguage(string extension) => string.Empty;
    public string GetDisplayName(string extension) => string.Empty;
    public FileTypeIcon? GetIcon(string extension) => null;
    public FileTypeIcon? GetIconForFileName(string fileName) => null;
    public IReadOnlyList<string> LanguageExtensions => Array.Empty<string>();
    public IReadOnlyList<string> IconExtensions => Array.Empty<string>();
    public IReadOnlyList<string> IconFileNames => Array.Empty<string>();
}

/// <summary>
/// Parses a package.toml manifest into a Package: the [package] identity, plus the list of editor
/// contributions, each loaded from its referenced *.editor.toml by EditorManifestLoader.
/// </summary>
public static class PackageManifestLoader
{
    private const string PackageSection = "package";
    private const string ContributesSection = "contributes";
    private const string SecretsSection = "secrets";

    private const string NameKey = "name";
    private const string PackageVersionKey = "package-version";
    private const string DeveloperToolsKey = "developer-tools";
    private const string KeyKey = "key";
    private const string DisplayNameKey = "display-name";
    private const string DescriptionKey = "description";

    private const string AllowValue = "allow";
    private const string BlockValue = "block";

    private static readonly IReadOnlyDictionary<string, string> EmptySecrets = new Dictionary<string, string>();

    /// <summary>
    /// Loads a package from a package.toml file, including all referenced editor contributions.
    /// descriptor supplies a bundled package's secret values and Developer Tools policy, and is null for a
    /// project package.
    /// origin tags PackageInfo so downstream read sites pick the right IO path.
    /// reader is the file-read primitive. Null selects DirectPackageReader (direct disk) for callers with no
    /// IResourceFileSystem to route through, such as tests and bundled discovery.
    /// </summary>
    public static Result<Package> LoadPackage(
        string packageTomlPath,
        BundledPackageDescriptor? descriptor = null,
        PackageOrigin origin = PackageOrigin.Bundled,
        IPackageReader? reader = null,
        IFileTypeCatalog? fileTypeCatalog = null)
    {
        reader ??= new DirectPackageReader();
        fileTypeCatalog ??= EmptyFileTypeCatalog.Instance;
        try
        {
            var packageFolder = Path.GetFullPath(Path.GetDirectoryName(packageTomlPath) ?? string.Empty);
            var readResult = reader.ReadAllText(packageTomlPath);
            if (readResult.IsFailure)
            {
                return Result.Fail($"Failed to read package manifest: {packageTomlPath}")
                    .WithErrors(readResult);
            }
            var toml = readResult.Value;

            var manifestResult = ManifestDeserializer.Deserialize<PackageManifest>(toml, packageTomlPath);
            if (manifestResult.IsFailure)
            {
                return Result<Package>.Fail(manifestResult.FirstErrorMessage)
                    .WithErrors(manifestResult);
            }
            var manifest = manifestResult.Value;

            var packageSection = manifest.Package;
            if (packageSection is null)
            {
                return Result.Fail($"Missing [{PackageSection}] section: {packageTomlPath}");
            }

            var packageName = packageSection.Name;
            if (string.IsNullOrEmpty(packageName))
            {
                return Result.Fail($"Package missing required '{NameKey}' field: {packageTomlPath}");
            }

            // One name grammar for every origin. The reserved "celbridge-" prefix is what marks a
            // bundled package, so a project package cannot impersonate one.
            if (!PackageName.IsValid(packageName))
            {
                return Result.Fail($"Package has invalid '{NameKey}' value '{packageName}': {packageTomlPath}. A package name must have at most {PackageConstants.MaxNameLength} characters, and must {NameIdentifier.Rule}.");
            }

            // A manifest that sets no version is the default version, and a malformed one fails the package.
            var packageVersionResult = SemanticVersion.ParseOptional(packageSection.PackageVersion);
            if (packageVersionResult.IsFailure)
            {
                return Result.Fail($"'{PackageVersionKey}': {packageVersionResult.FirstErrorMessage}");
            }
            var packageVersion = packageVersionResult.Value;

            var manifestPolicyResult = ParseDeveloperToolsPolicy(packageSection.DeveloperTools, packageTomlPath);
            if (manifestPolicyResult.IsFailure)
            {
                return Result.Fail(manifestPolicyResult.FirstErrorMessage);
            }
            var manifestPolicy = manifestPolicyResult.Value;

            // The block wins when either the manifest or the bundling module asks for it.
            var developerToolsPolicy = DeveloperToolsPolicy.Allow;
            if (manifestPolicy == DeveloperToolsPolicy.Block
                || descriptor?.DeveloperToolsPolicy == DeveloperToolsPolicy.Block)
            {
                developerToolsPolicy = DeveloperToolsPolicy.Block;
            }

            var packageSecrets = descriptor?.Secrets ?? EmptySecrets;

            var declarationsResult = ParseSecretDeclarations(manifest.Secrets, packageSecrets, packageTomlPath);
            if (declarationsResult.IsFailure)
            {
                return Result.Fail(declarationsResult.FirstErrorMessage);
            }
            var secretDeclarations = declarationsResult.Value;

            var packageInfo = new PackageInfo
            {
                Name = packageName,
                Title = packageSection.Title ?? string.Empty,
                PackageFolder = packageFolder,
                Secrets = packageSecrets,
                SecretDeclarations = secretDeclarations.AsReadOnly(),
                DeveloperToolsPolicy = developerToolsPolicy,
                Origin = origin,
                PackageVersion = packageVersion
            };

            var editorsResult = LoadEditors(manifest, packageInfo, packageTomlPath, packageFolder, reader, fileTypeCatalog);
            if (editorsResult.IsFailure)
            {
                return Result<Package>.Fail(editorsResult.FirstErrorMessage)
                    .WithErrors(editorsResult);
            }
            var editors = editorsResult.Value;

            var package = new Package
            {
                Info = packageInfo,
                Editors = editors.AsReadOnly(),
                UnknownFields = CollectUnknownFields(manifest)
            };

            return Result<Package>.Ok(package);
        }
        catch (Exception ex)
        {
            return Result.Fail($"Failed to load package: {packageTomlPath}").WithException(ex);
        }
    }

    private static Result<List<EditorContribution>> LoadEditors(
        PackageManifest manifest,
        PackageInfo packageInfo,
        string packageTomlPath,
        string packageFolder,
        IPackageReader reader,
        IFileTypeCatalog fileTypeCatalog)
    {
        var editors = new List<EditorContribution>();

        var editorManifestPaths = manifest.Contributes?.Editors;
        if (editorManifestPaths is null)
        {
            return editors;
        }

        foreach (var relativePath in editorManifestPaths)
        {
            if (!relativePath.EndsWith(PackageConstants.EditorManifestExtension, StringComparison.Ordinal))
            {
                return Result.Fail(
                    $"Editor manifest reference '{relativePath}' must use the '{PackageConstants.EditorManifestExtension}' extension: {packageTomlPath}");
            }

            var fullPath = Path.Combine(packageFolder, relativePath);
            var loadResult = EditorManifestLoader.LoadEditor(fullPath, packageInfo, reader, fileTypeCatalog);
            if (loadResult.IsFailure)
            {
                // The reason is folded into the message rather than nested, because the
                // package load failure reports only the first error message.
                return Result<List<EditorContribution>>.Fail(
                    $"Package '{packageInfo.Name}' has an invalid editor manifest '{relativePath}': {loadResult.FirstErrorMessage}")
                    .WithErrors(loadResult);
            }
            var contribution = loadResult.Value;

            if (editors.Any(e => string.Equals(e.Id, contribution.Id, StringComparison.Ordinal)))
            {
                return Result.Fail(
                    $"Package '{packageInfo.Name}' declares more than one editor with id '{contribution.Id}': {packageTomlPath}");
            }

            editors.Add(contribution);
        }

        return editors;
    }

    private static Result<DeveloperToolsPolicy> ParseDeveloperToolsPolicy(string? value, string packageTomlPath)
    {
        if (value is null)
        {
            return DeveloperToolsPolicy.Allow;
        }

        if (string.Equals(value, AllowValue, StringComparison.Ordinal))
        {
            return DeveloperToolsPolicy.Allow;
        }

        if (string.Equals(value, BlockValue, StringComparison.Ordinal))
        {
            return DeveloperToolsPolicy.Block;
        }

        return Result<DeveloperToolsPolicy>.Fail(
            $"Package has invalid '{DeveloperToolsKey}' value '{value}': {packageTomlPath}. Use \"{AllowValue}\" or \"{BlockValue}\".");
    }

    private static Result<List<SecretDeclaration>> ParseSecretDeclarations(
        List<ManifestSecretEntry> entries,
        IReadOnlyDictionary<string, string> descriptorSecrets,
        string packageTomlPath)
    {
        var declarations = new List<SecretDeclaration>();

        foreach (var entry in entries)
        {
            var key = entry.Key;
            if (string.IsNullOrEmpty(key))
            {
                return Result.Fail($"Secret declaration missing required '{KeyKey}' field: {packageTomlPath}");
            }

            if (!KeyIdentifier.IsValid(key))
            {
                return Result.Fail($"Secret key '{key}' must {KeyIdentifier.Rule}: {packageTomlPath}");
            }

            if (declarations.Any(declaration => string.Equals(declaration.Key, key, StringComparison.Ordinal)))
            {
                return Result.Fail($"Duplicate secret key '{key}': {packageTomlPath}");
            }

            if (descriptorSecrets.ContainsKey(key))
            {
                return Result.Fail(
                    $"Secret key '{key}' matches a secret that the bundling module supplies: {packageTomlPath}");
            }

            var displayName = entry.DisplayName;
            if (string.IsNullOrEmpty(displayName))
            {
                return Result.Fail($"Secret '{key}' missing required '{DisplayNameKey}' field: {packageTomlPath}");
            }

            var description = entry.Description;
            if (string.IsNullOrEmpty(description))
            {
                return Result.Fail($"Secret '{key}' missing required '{DescriptionKey}' field: {packageTomlPath}");
            }

            var declaration = new SecretDeclaration
            {
                Key = key,
                DisplayName = displayName,
                Description = description
            };
            declarations.Add(declaration);
        }

        return declarations;
    }

    // Every field the manifest declares that the host does not define, named by its section.
    private static IReadOnlyList<string> CollectUnknownFields(PackageManifest manifest)
    {
        var unknownFields = new List<string>();

        unknownFields.AddRange(manifest.UnknownKeys.Keys);
        AddUnknownKeys(manifest.Package?.UnknownKeys, PackageSection, unknownFields);
        AddUnknownKeys(manifest.Contributes?.UnknownKeys, ContributesSection, unknownFields);

        foreach (var entry in manifest.Secrets)
        {
            AddUnknownKeys(entry.UnknownKeys, SecretsSection, unknownFields);
        }

        return unknownFields.AsReadOnly();
    }

    private static void AddUnknownKeys(
        Dictionary<string, object?>? unknownKeys,
        string sectionName,
        List<string> unknownFields)
    {
        if (unknownKeys is null)
        {
            return;
        }

        foreach (var key in unknownKeys.Keys)
        {
            unknownFields.Add($"{sectionName}.{key}");
        }
    }
}
