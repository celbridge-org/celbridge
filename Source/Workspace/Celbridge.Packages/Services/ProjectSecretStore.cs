using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Celbridge.Logging;
using Celbridge.Messaging;
using Celbridge.Projects;
using Celbridge.Settings;
using Uno.Extensions.Equality;

namespace Celbridge.Packages;

/// <summary>
/// One encrypted value in secrets.json, with its AES-GCM nonce and tag.
/// </summary>
[ImplicitKeys(IsEnabled = false)]
internal sealed record StoredSecret
{
    [JsonPropertyName("package")]
    public string PackageName { get; init; } = string.Empty;

    [JsonPropertyName("key")]
    public string Key { get; init; } = string.Empty;

    [JsonPropertyName("nonce")]
    public string Nonce { get; init; } = string.Empty;

    [JsonPropertyName("ciphertext")]
    public string Ciphertext { get; init; } = string.Empty;

    [JsonPropertyName("tag")]
    public string Tag { get; init; } = string.Empty;

    [JsonIgnore]
    public SecretId Id => new(PackageName, Key);
}

/// <summary>
/// The content of secrets.json.
/// </summary>
internal sealed record SecretsFile
{
    [JsonPropertyName("secrets")]
    public List<StoredSecret?>? Secrets { get; init; }
}

/// <summary>
/// Keeps the loaded project's secrets in secrets.json, at the top of the project data folder. Each value is
/// encrypted with AES-GCM. One encryption key serves every project, and the platform's secure store keeps
/// the key as a Protected setting.
/// </summary>
internal sealed class ProjectSecretStore : IProjectSecretStore
{
    private const string SecretsFileName = "secrets.json";
    private const string TemporaryFileExtension = ".tmp";
    private const int EncryptionKeySize = 32;
    private const int NonceSize = 12;
    private const int TagSize = 16;

    private static readonly JsonSerializerOptions FileOptions = new()
    {
        WriteIndented = true
    };

    private readonly ILogger<ProjectSecretStore> _logger;
    private readonly ILocalFileSystem _fileSystem;
    private readonly ISettingsService _settingsService;
    private readonly IMessengerService _messengerService;
    private readonly string _secretsFilePath;
    private readonly Lock _lock = new();
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly HashSet<SecretId> _reportedSecrets = new();

    private List<StoredSecret>? _storedSecrets;
    private byte[]? _encryptionKey;
    private bool _encryptionKeyReadFailed;

    public ProjectSecretStore(
        ILogger<ProjectSecretStore> logger,
        ILocalFileSystem fileSystem,
        ISettingsService settingsService,
        IMessengerService messengerService,
        IProjectService projectService)
    {
        _logger = logger;
        _fileSystem = fileSystem;
        _settingsService = settingsService;
        _messengerService = messengerService;

        var project = projectService.CurrentProject;
        Guard.IsNotNull(project);
        _secretsFilePath = Path.Combine(project.ProjectDataFolderPath, SecretsFileName);
    }

    public bool IsAvailable => _settingsService.IsScopeAvailable(SettingScope.Protected)
        && AesGcm.IsSupported;

    public bool HasValue(SecretId secretId)
    {
        if (!IsAvailable)
        {
            return false;
        }

        lock (_lock)
        {
            var storedSecrets = LoadStoredSecretsOrEmpty();

            var storedSecret = storedSecrets.FirstOrDefault(secret => secret.Id == secretId);
            if (storedSecret is null)
            {
                return false;
            }

            var decryptResult = DecryptStoredSecret(storedSecret);

            return decryptResult.IsSuccess;
        }
    }

    public IReadOnlyDictionary<string, string> GetSecrets(string packageName)
    {
        var secrets = new Dictionary<string, string>();

        if (!IsAvailable)
        {
            return secrets;
        }

        lock (_lock)
        {
            var storedSecrets = LoadStoredSecretsOrEmpty();

            foreach (var storedSecret in storedSecrets)
            {
                if (!string.Equals(storedSecret.PackageName, packageName, StringComparison.Ordinal))
                {
                    continue;
                }

                var decryptResult = DecryptStoredSecret(storedSecret);
                if (decryptResult.IsFailure)
                {
                    continue;
                }

                secrets[storedSecret.Key] = decryptResult.Value;
            }
        }

        return secrets;
    }

    public async Task<Result> SetValueAsync(SecretId secretId, string value)
    {
        if (!IsAvailable)
        {
            return Result.Fail("The platform has no secure store for secrets");
        }

        if (string.IsNullOrEmpty(value))
        {
            return Result.Fail($"The value for {secretId} is empty");
        }

        await _writeGate.WaitAsync();
        try
        {
            List<StoredSecret> updatedSecrets;
            string fileContent;
            lock (_lock)
            {
                var loadResult = LoadStoredSecrets();
                if (loadResult.IsFailure)
                {
                    return Result.Fail($"Failed to store {secretId}")
                        .WithErrors(loadResult);
                }
                var storedSecrets = loadResult.Value;

                var keyResult = AcquireEncryptionKey();
                if (keyResult.IsFailure)
                {
                    return Result.Fail($"Failed to store {secretId}")
                        .WithErrors(keyResult);
                }
                var encryptionKey = keyResult.Value;

                var storedSecret = Encrypt(encryptionKey, secretId, value);

                updatedSecrets = storedSecrets
                    .Where(secret => secret.Id != secretId)
                    .ToList();
                updatedSecrets.Add(storedSecret);

                fileContent = Serialize(updatedSecrets);
            }

            var writeResult = await WriteFileAsync(fileContent);
            if (writeResult.IsFailure)
            {
                return Result.Fail($"Failed to store {secretId}")
                    .WithErrors(writeResult);
            }

            // The store keeps the new list only after the file contains it. So a page gets only saved values.
            lock (_lock)
            {
                _storedSecrets = updatedSecrets;
                _reportedSecrets.Remove(secretId);
            }
        }
        finally
        {
            _writeGate.Release();
        }

        _messengerService.Send(new ProjectSecretsChangedMessage(secretId.PackageName));

        return Result.Ok();
    }

    public async Task<Result> RemoveValueAsync(SecretId secretId)
    {
        await _writeGate.WaitAsync();
        try
        {
            List<StoredSecret> updatedSecrets;
            string fileContent;
            lock (_lock)
            {
                var loadResult = LoadStoredSecrets();
                if (loadResult.IsFailure)
                {
                    return Result.Fail($"Failed to remove {secretId}")
                        .WithErrors(loadResult);
                }
                var storedSecrets = loadResult.Value;

                updatedSecrets = storedSecrets
                    .Where(secret => secret.Id != secretId)
                    .ToList();
                if (updatedSecrets.Count == storedSecrets.Count)
                {
                    return Result.Ok();
                }

                fileContent = Serialize(updatedSecrets);
            }

            var writeResult = await WriteFileAsync(fileContent);
            if (writeResult.IsFailure)
            {
                return Result.Fail($"Failed to remove {secretId}")
                    .WithErrors(writeResult);
            }

            lock (_lock)
            {
                _storedSecrets = updatedSecrets;
                _reportedSecrets.Remove(secretId);
            }
        }
        finally
        {
            _writeGate.Release();
        }

        _messengerService.Send(new ProjectSecretsChangedMessage(secretId.PackageName));

        return Result.Ok();
    }

    // The associated data starts with the length of the package's name, followed by the name and the secret's key.
    // The length marks where the name ends, so no two secrets share their associated data, whatever characters
    // their names contain.
    private static byte[] GetAssociatedData(SecretId secretId)
    {
        return Encoding.UTF8.GetBytes($"{secretId.PackageName.Length}:{secretId.PackageName}/{secretId.Key}");
    }

    private List<StoredSecret> LoadStoredSecretsOrEmpty()
    {
        var loadResult = LoadStoredSecrets();
        if (loadResult.IsFailure)
        {
            _logger.LogWarning(loadResult, "Failed to read the project's secrets");
            return new List<StoredSecret>();
        }

        return loadResult.Value;
    }

    // Reads secrets.json once in the store's lifetime. A read that fails is tried again on the next call. A
    // file that is not valid JSON counts as empty, so the next save replaces the file. The store drops each row
    // that lacks a package or a key.
    private Result<List<StoredSecret>> LoadStoredSecrets()
    {
        if (_storedSecrets is not null)
        {
            return _storedSecrets;
        }

        var infoResult = SyncRunner.Run(() => _fileSystem.GetInfoAsync(_secretsFilePath));
        var fileExists = infoResult.IsSuccess
            && infoResult.Value.Kind == StorageItemKind.File;
        if (!fileExists)
        {
            _storedSecrets = new List<StoredSecret>();
            return _storedSecrets;
        }

        var readResult = SyncRunner.Run(() => _fileSystem.ReadAllTextAsync(_secretsFilePath));
        if (readResult.IsFailure)
        {
            return Result<List<StoredSecret>>.Fail($"Failed to read {_secretsFilePath}")
                .WithErrors(readResult);
        }
        var json = readResult.Value;

        List<StoredSecret?> rows;
        try
        {
            var secretsFile = JsonSerializer.Deserialize<SecretsFile>(json, FileOptions);
            rows = secretsFile?.Secrets ?? new List<StoredSecret?>();
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "The project's secrets file is not valid JSON, so the store starts empty");
            rows = new List<StoredSecret?>();
        }

        _storedSecrets = rows
            .OfType<StoredSecret>()
            .Where(row => !string.IsNullOrEmpty(row.PackageName)
                && !string.IsNullOrEmpty(row.Key))
            .ToList();

        return _storedSecrets;
    }

    private static string Serialize(List<StoredSecret> storedSecrets)
    {
        var secretsFile = new SecretsFile
        {
            Secrets = storedSecrets.Cast<StoredSecret?>().ToList()
        };

        return JsonSerializer.Serialize(secretsFile, FileOptions);
    }

    // Writes to a temporary file, then moves the file into place. So a crash never leaves secrets.json
    // partly written.
    private async Task<Result> WriteFileAsync(string fileContent)
    {
        var folder = Path.GetDirectoryName(_secretsFilePath);
        Guard.IsNotNullOrEmpty(folder);

        var createFolderResult = await _fileSystem.CreateFolderAsync(folder);
        if (createFolderResult.IsFailure)
        {
            return Result.Fail($"Failed to create the project data folder: {folder}")
                .WithErrors(createFolderResult);
        }

        var temporaryPath = $"{_secretsFilePath}.{Guid.NewGuid():N}{TemporaryFileExtension}";

        var writeResult = await _fileSystem.WriteAllTextAsync(temporaryPath, fileContent);
        if (writeResult.IsFailure)
        {
            return Result.Fail($"Failed to write {_secretsFilePath}")
                .WithErrors(writeResult);
        }

        var moveResult = await _fileSystem.MoveFileAsync(temporaryPath, _secretsFilePath, overwrite: true);
        if (moveResult.IsFailure)
        {
            await _fileSystem.DeleteFileAsync(temporaryPath);

            return Result.Fail($"Failed to write {_secretsFilePath}")
                .WithErrors(moveResult);
        }

        return Result.Ok();
    }

    // Reads the encryption key once, then keeps the key in memory for the store's lifetime. After a failed
    // read, the store reads the key again only to save a value. So a user who denies the Keychain prompt sees
    // the prompt again only at the next save.
    private Result<byte[]> ReadEncryptionKey()
    {
        if (_encryptionKey is not null)
        {
            return _encryptionKey;
        }

        if (_encryptionKeyReadFailed)
        {
            return Result<byte[]>.Fail("The encryption key could not be read");
        }

        var keyResult = _settingsService.TryGet(SettingCatalog.Secrets.EncryptionKey);
        if (keyResult.IsFailure)
        {
            _encryptionKeyReadFailed = true;
            _logger.LogWarning(keyResult, "The encryption key could not be read, so the project's secrets are unavailable");

            return Result<byte[]>.Fail("The encryption key could not be read")
                .WithErrors(keyResult);
        }

        var cacheResult = CacheEncryptionKey(keyResult.Value);
        if (cacheResult.IsFailure)
        {
            _encryptionKeyReadFailed = true;
            _logger.LogWarning(cacheResult, "The stored encryption key is not valid, so the project's secrets are unavailable");
        }

        return cacheResult;
    }

    // Creates the encryption key when none is stored. Two instances that create a key at once get the same
    // stored key.
    private Result<byte[]> AcquireEncryptionKey()
    {
        if (_encryptionKey is not null)
        {
            return _encryptionKey;
        }

        var newKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(EncryptionKeySize));

        var keyResult = _settingsService.TryGetOrAdd(SettingCatalog.Secrets.EncryptionKey, newKey);
        if (keyResult.IsFailure)
        {
            return Result<byte[]>.Fail("The encryption key could not be created")
                .WithErrors(keyResult);
        }

        var cacheResult = CacheEncryptionKey(keyResult.Value);
        if (cacheResult.IsSuccess)
        {
            _encryptionKeyReadFailed = false;
            return cacheResult;
        }

        // A stored key of the wrong length or form fails to decrypt every value, so a new key replaces it.
        try
        {
            _settingsService.Set(SettingCatalog.Secrets.EncryptionKey, newKey);
        }
        catch (InvalidOperationException ex)
        {
            return Result<byte[]>.Fail("The encryption key could not be replaced")
                .WithException(ex);
        }

        _encryptionKeyReadFailed = false;

        return CacheEncryptionKey(newKey);
    }

    private Result<byte[]> CacheEncryptionKey(string encodedKey)
    {
        byte[] encryptionKey;
        try
        {
            encryptionKey = Convert.FromBase64String(encodedKey);
        }
        catch (FormatException)
        {
            return Result<byte[]>.Fail("The stored encryption key is not valid base64");
        }

        if (encryptionKey.Length != EncryptionKeySize)
        {
            return Result<byte[]>.Fail($"The stored encryption key is {encryptionKey.Length} bytes, and must be {EncryptionKeySize}");
        }

        _encryptionKey = encryptionKey;

        return encryptionKey;
    }

    // Logs a failed key read only once in the store's lifetime. Each value that fails to decrypt is also logged
    // only once.
    private Result<string> DecryptStoredSecret(StoredSecret storedSecret)
    {
        var keyResult = ReadEncryptionKey();
        if (keyResult.IsFailure)
        {
            return Result<string>.Fail("The encryption key is not available")
                .WithErrors(keyResult);
        }
        var encryptionKey = keyResult.Value;

        var decryptResult = Decrypt(encryptionKey, storedSecret);
        if (decryptResult.IsFailure)
        {
            if (_reportedSecrets.Add(storedSecret.Id))
            {
                _logger.LogWarning(decryptResult, "Secret '{Key}' of package '{PackageName}' failed to decrypt", storedSecret.Key, storedSecret.PackageName);
            }
        }

        return decryptResult;
    }

    private static StoredSecret Encrypt(byte[] encryptionKey, SecretId secretId, string value)
    {
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var plaintext = Encoding.UTF8.GetBytes(value);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[TagSize];
        var associatedData = GetAssociatedData(secretId);

        using var aesGcm = new AesGcm(encryptionKey, TagSize);
        aesGcm.Encrypt(nonce, plaintext, ciphertext, tag, associatedData);

        var storedSecret = new StoredSecret
        {
            PackageName = secretId.PackageName,
            Key = secretId.Key,
            Nonce = Convert.ToBase64String(nonce),
            Ciphertext = Convert.ToBase64String(ciphertext),
            Tag = Convert.ToBase64String(tag)
        };

        return storedSecret;
    }

    // The associated data binds each value to the row's package and key. So a value copied to another row fails
    // to decrypt.
    private static Result<string> Decrypt(byte[] encryptionKey, StoredSecret storedSecret)
    {
        try
        {
            var nonce = Convert.FromBase64String(storedSecret.Nonce);
            var ciphertext = Convert.FromBase64String(storedSecret.Ciphertext);
            var tag = Convert.FromBase64String(storedSecret.Tag);
            var plaintext = new byte[ciphertext.Length];
            var associatedData = GetAssociatedData(storedSecret.Id);

            using var aesGcm = new AesGcm(encryptionKey, TagSize);
            aesGcm.Decrypt(nonce, ciphertext, tag, plaintext, associatedData);

            return Encoding.UTF8.GetString(plaintext);
        }
        catch (Exception ex) when (ex is FormatException
            || ex is ArgumentException
            || ex is CryptographicException)
        {
            return Result<string>.Fail("The stored value could not be decrypted");
        }
    }
}
