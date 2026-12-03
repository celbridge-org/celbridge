namespace Celbridge.Core;

/// <summary>
/// The rule for a key, which code reads as an identifier. For example, a page reads a secret's key as a property
/// of client.secrets. A key uses lowercase ASCII letters and digits, starts with a letter, and separates words with
/// single underscores, for example "agent_api_key".
/// </summary>
public static class KeyIdentifier
{
    /// <summary>
    /// The rule as a phrase that follows "must", for error messages.
    /// </summary>
    public const string Rule =
        "use only lowercase ASCII letters and digits, start with a letter, and separate words with single underscores";

    /// <summary>
    /// Returns true when the value follows the rule for a key.
    /// </summary>
    public static bool IsValid(string? value)
    {
        return IdentifierGrammar.IsValid(value, '_');
    }
}
