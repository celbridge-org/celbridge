using System.Text;
using Celbridge.FileSystem;
using Celbridge.Platform;
using Celbridge.Settings.Services;
using Celbridge.Utilities;

namespace Celbridge.Settings.Platform;

/// <summary>
/// Windows credential store. It encrypts each secret with DPAPI, and keeps the ciphertext in a separate file.
/// The files live in the Credentials folder of the application's local data folder. The DPAPI entropy is
/// derived from the key, so each credential is bound to its own file. Reports itself unavailable on other
/// platforms.
/// </summary>
internal sealed class DpapiCredentialStore : ICredentialStore
{
    private const string CredentialsFolderName = "Credentials";
    private const string CredentialFileExtension = ".bin";
    private const string TemporaryFileExtension = ".tmp";

    private readonly DpapiCredentialProtector _protector;
    private readonly ILocalFileSystem _fileSystem;
    private readonly string _credentialsFolder;

    public DpapiCredentialStore(ILocalFileSystem fileSystem, IAppEnvironment appEnvironment)
        : this(fileSystem, Path.Combine(appEnvironment.LocalApplicationDataFolderPath, CredentialsFolderName))
    {
    }

    // Lets tests point the store at a temporary folder. The public constructor above is the one DI resolves.
    internal DpapiCredentialStore(ILocalFileSystem fileSystem, string credentialsFolder)
    {
        _protector = new DpapiCredentialProtector();
        _fileSystem = fileSystem;
        _credentialsFolder = credentialsFolder;
    }

    public bool IsAvailable => _protector.IsAvailable;

    public Result StoreCredential(string key, byte[] secret)
    {
        return WriteCredential(key, secret, overwrite: true);
    }

    public Result AddCredential(string key, byte[] secret)
    {
        if (ContainsCredential(key))
        {
            return KeepOrReplaceCredential(key, secret);
        }

        var writeResult = WriteCredential(key, secret, overwrite: false);
        if (writeResult.IsFailure
            && ContainsCredential(key))
        {
            // Another instance added the credential first, and that credential stays in place.
            return Result.Ok();
        }

        return writeResult;
    }

    public Result<byte[]> RetrieveCredential(string key)
    {
        var pathResult = GetCredentialPath(key);
        if (pathResult.IsFailure)
        {
            return Result<byte[]>.Fail(pathResult.FirstErrorMessage);
        }
        var credentialPath = pathResult.Value;

        if (!ContainsCredential(key))
        {
            return Result<byte[]>.Fail($"No credential is stored for '{key}'");
        }

        var readResult = SyncRunner.Run(() => _fileSystem.ReadAllBytesAsync(credentialPath));
        if (readResult.IsFailure)
        {
            return Result<byte[]>.Fail("A stored credential could not be read")
                .WithErrors(readResult);
        }
        var protectedData = readResult.Value;

        var entropy = Encoding.UTF8.GetBytes(key);

        var unprotectResult = _protector.Unprotect(protectedData, entropy);
        if (unprotectResult.IsFailure)
        {
            return Result<byte[]>.Fail("A stored credential could not be read")
                .WithErrors(unprotectResult);
        }

        return unprotectResult.Value;
    }

    public bool ContainsCredential(string key)
    {
        var pathResult = GetCredentialPath(key);
        if (pathResult.IsFailure)
        {
            return false;
        }
        var credentialPath = pathResult.Value;

        // Presence is a file probe that never decrypts.
        var infoResult = SyncRunner.Run(() => _fileSystem.GetInfoAsync(credentialPath));

        return infoResult.IsSuccess
            && infoResult.Value.Kind == StorageItemKind.File;
    }

    public Result DeleteCredential(string key)
    {
        var pathResult = GetCredentialPath(key);
        if (pathResult.IsFailure)
        {
            return Result.Fail(pathResult.FirstErrorMessage);
        }
        var credentialPath = pathResult.Value;

        if (!ContainsCredential(key))
        {
            return Result.Ok();
        }

        var deleteResult = SyncRunner.Run(() => _fileSystem.DeleteFileAsync(credentialPath));
        if (deleteResult.IsFailure)
        {
            return Result.Fail($"Failed to delete credential '{key}'")
                .WithErrors(deleteResult);
        }

        return Result.Ok();
    }

    // DPAPI decrypts a credential only for the user and computer that encrypted it. So a stored credential that
    // fails to decrypt is lost for good, and the new secret replaces it. A failed file read may succeed later,
    // so the file stays in place.
    private Result KeepOrReplaceCredential(string key, byte[] secret)
    {
        var pathResult = GetCredentialPath(key);
        if (pathResult.IsFailure)
        {
            return Result.Fail(pathResult.FirstErrorMessage);
        }
        var credentialPath = pathResult.Value;

        var readResult = SyncRunner.Run(() => _fileSystem.ReadAllBytesAsync(credentialPath));
        if (readResult.IsFailure)
        {
            return Result.Fail($"Failed to read credential '{key}'")
                .WithErrors(readResult);
        }
        var protectedData = readResult.Value;

        var entropy = Encoding.UTF8.GetBytes(key);

        var unprotectResult = _protector.Unprotect(protectedData, entropy);
        if (unprotectResult.IsSuccess)
        {
            return Result.Ok();
        }

        return WriteCredential(key, secret, overwrite: true);
    }

    // Writes the ciphertext to a temporary file, then moves the file into place. So a reader never sees a
    // credential file that is only partly written.
    private Result WriteCredential(string key, byte[] secret, bool overwrite)
    {
        var pathResult = GetCredentialPath(key);
        if (pathResult.IsFailure)
        {
            return Result.Fail(pathResult.FirstErrorMessage);
        }
        var credentialPath = pathResult.Value;

        var entropy = Encoding.UTF8.GetBytes(key);

        var protectResult = _protector.Protect(secret, entropy);
        if (protectResult.IsFailure)
        {
            return Result.Fail($"Failed to store credential '{key}'")
                .WithErrors(protectResult);
        }
        var protectedData = protectResult.Value;

        var createFolderResult = SyncRunner.Run(() => _fileSystem.CreateFolderAsync(_credentialsFolder));
        if (createFolderResult.IsFailure)
        {
            return Result.Fail($"Failed to create the credentials folder: {_credentialsFolder}")
                .WithErrors(createFolderResult);
        }

        var temporaryPath = $"{credentialPath}.{Guid.NewGuid():N}{TemporaryFileExtension}";

        var writeResult = SyncRunner.Run(() => _fileSystem.WriteAllBytesAsync(temporaryPath, protectedData));
        if (writeResult.IsFailure)
        {
            return Result.Fail($"Failed to store credential '{key}'")
                .WithErrors(writeResult);
        }

        var moveResult = SyncRunner.Run(() => _fileSystem.MoveFileAsync(temporaryPath, credentialPath, overwrite));
        if (moveResult.IsFailure)
        {
            SyncRunner.Run(() => _fileSystem.DeleteFileAsync(temporaryPath));

            return Result.Fail($"Failed to store credential '{key}'")
                .WithErrors(moveResult);
        }

        return Result.Ok();
    }

    // Names a credential's file after its key in lowercase snake case. For example, the key
    // "Secrets.EncryptionKey" gets the file "secrets_encryption_key.bin".
    private Result<string> GetCredentialPath(string key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return Result<string>.Fail("A credential key must not be empty");
        }

        var fileName = new StringBuilder();
        var previousCharacter = '\0';
        foreach (var character in key)
        {
            if (character == '.')
            {
                fileName.Append('_');
            }
            else if (char.IsAsciiLetterUpper(character))
            {
                if (char.IsAsciiLetterLower(previousCharacter)
                    || char.IsAsciiDigit(previousCharacter))
                {
                    fileName.Append('_');
                }
                fileName.Append(char.ToLowerInvariant(character));
            }
            else if (char.IsAsciiLetterLower(character)
                || char.IsAsciiDigit(character))
            {
                fileName.Append(character);
            }
            else
            {
                return Result<string>.Fail($"Credential key '{key}' must use only ASCII letters, digits and dots");
            }

            previousCharacter = character;
        }

        fileName.Append(CredentialFileExtension);

        return Path.Combine(_credentialsFolder, fileName.ToString());
    }
}
