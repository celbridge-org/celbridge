using Celbridge.Packages;

namespace Celbridge.Documents.Helpers;

/// <summary>
/// Builds a package's secrets map. Each page of the package gets the map in its capability context.
/// </summary>
internal static class PackageSecrets
{
    /// <summary>
    /// Returns the bundling module's secrets for the package, plus the stored value of each declared secret.
    /// A declared secret with no stored value is left out.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Build(PackageInfo package, IProjectSecretStore secretStore)
    {
        var secrets = new Dictionary<string, string>(package.Secrets);

        // Read the store only for a package that declares a secret. So the store reads the encryption key only
        // when a page can use a stored value.
        if (package.SecretDeclarations.Count == 0)
        {
            return secrets;
        }

        var storedSecrets = secretStore.GetSecrets(package.Name);
        foreach (var declaration in package.SecretDeclarations)
        {
            if (storedSecrets.TryGetValue(declaration.Key, out var value))
            {
                secrets[declaration.Key] = value;
            }
        }

        return secrets;
    }
}
