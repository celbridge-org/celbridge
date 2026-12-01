namespace Celbridge.Core;

/// <summary>
/// The rule for a name, which identifies a thing, for example a package. A name uses lowercase ASCII letters and
/// digits, starts with a letter, and separates words with single hyphens, for example "sound-fx".
/// </summary>
public static class NameIdentifier
{
    /// <summary>
    /// The rule as a phrase that follows "must", for error messages.
    /// </summary>
    public const string Rule =
        "use only lowercase ASCII letters and digits, start with a letter, and separate words with single hyphens";

    /// <summary>
    /// Returns true when the value follows the rule for a name.
    /// </summary>
    public static bool IsValid(string? value)
    {
        return IdentifierGrammar.IsValid(value, '-');
    }
}
