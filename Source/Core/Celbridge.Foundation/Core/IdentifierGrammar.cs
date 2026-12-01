namespace Celbridge.Core;

/// <summary>
/// The grammar every identifier follows: lowercase ASCII letters and digits, a letter first, and words joined by
/// single separators. NameIdentifier and KeyIdentifier each choose one separator, so no identifier mixes the two.
/// </summary>
internal static class IdentifierGrammar
{
    // The ASCII-only character set is deliberate. It blocks lookalike letters from other alphabets, for example a
    // Cyrillic 'o' in place of the ASCII 'o'. Don't relax it to char.IsLetter or similar.
    public static bool IsValid(string? value, char separator)
    {
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        if (!char.IsAsciiLetterLower(value[0]))
        {
            return false;
        }

        // A trailing separator would end the identifier with an empty word.
        if (value[^1] == separator)
        {
            return false;
        }

        var previousCharacter = '\0';
        foreach (var character in value)
        {
            if (character == separator)
            {
                // Two separators in a row would leave an empty word between them.
                if (previousCharacter == separator)
                {
                    return false;
                }
            }
            else if (!char.IsAsciiLetterLower(character)
                && !char.IsAsciiDigit(character))
            {
                return false;
            }

            previousCharacter = character;
        }

        return true;
    }
}
