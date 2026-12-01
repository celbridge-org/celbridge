namespace Celbridge.Packages;

/// <summary>
/// Keeps the loaded project's secrets, encrypted on the user's computer. A SecretId names each secret, by the
/// package's name and the secret's key.
/// </summary>
public interface IProjectSecretStore
{
    /// <summary>
    /// Returns true when the platform has a secure store for the encryption key, and supports AES-GCM.
    /// Otherwise the store stays empty.
    /// </summary>
    bool IsAvailable { get; }

    /// <summary>
    /// Returns true when a value is stored for the secret, and the value decrypts.
    /// </summary>
    bool HasValue(SecretId secretId);

    /// <summary>
    /// Returns the package's stored secrets by key. A value that fails to decrypt is left out.
    /// </summary>
    IReadOnlyDictionary<string, string> GetSecrets(string packageName);

    /// <summary>
    /// Stores a value for the secret, replacing any stored value, and sends ProjectSecretsChangedMessage.
    /// </summary>
    Task<Result> SetValueAsync(SecretId secretId, string value);

    /// <summary>
    /// Removes the stored value for the secret, and sends ProjectSecretsChangedMessage. Succeeds when no value
    /// is stored.
    /// </summary>
    Task<Result> RemoveValueAsync(SecretId secretId);
}

/// <summary>
/// Names one secret in the project secret store, by the package's name and the secret's key. The key is a
/// KeyIdentifier.
/// </summary>
public sealed partial record SecretId(string PackageName, string Key)
{
    /// <summary>
    /// Describes the secret in error messages, for example "secret 'api_key' of package 'acme-agent'".
    /// </summary>
    public override string ToString()
    {
        return $"secret '{Key}' of package '{PackageName}'";
    }
}
