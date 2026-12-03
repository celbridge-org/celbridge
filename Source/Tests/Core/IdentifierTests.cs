namespace Celbridge.Tests.Core;

/// <summary>
/// Covers the shared identifier grammar through its two rules: names, which use hyphens, and keys, which use
/// underscores.
/// </summary>
[TestFixture]
public class IdentifierTests
{
    // A Cyrillic 'o' (U+043E), built at runtime so the source stays ASCII.
    private static readonly string CyrillicO = ((char)0x043E).ToString();

    [TestCase("a", Description = "single letter")]
    [TestCase("sound", Description = "single word")]
    [TestCase("sound-fx", Description = "two words")]
    [TestCase("sound-fx-2", Description = "digit word")]
    [TestCase("a1b2", Description = "letters and digits")]
    public void NameIdentifier_WellFormedName_IsValid(string value)
    {
        NameIdentifier.IsValid(value).Should().BeTrue();
    }

    [TestCase(null, Description = "null")]
    [TestCase("", Description = "empty")]
    [TestCase("Sound-fx", Description = "uppercase")]
    [TestCase("1sound", Description = "digit first")]
    [TestCase("-sound", Description = "leading hyphen")]
    [TestCase("sound-", Description = "trailing hyphen")]
    [TestCase("sound--fx", Description = "doubled hyphen")]
    [TestCase("sound_fx", Description = "underscore")]
    [TestCase("sound-f_x", Description = "both separators")]
    [TestCase("sound.fx", Description = "dot")]
    [TestCase("sound fx", Description = "space")]
    public void NameIdentifier_MalformedName_IsNotValid(string? value)
    {
        NameIdentifier.IsValid(value).Should().BeFalse();
    }

    [TestCase("a", Description = "single letter")]
    [TestCase("agent", Description = "single word")]
    [TestCase("agent_api_key", Description = "three words")]
    [TestCase("key_2", Description = "digit word")]
    [TestCase("a1b2", Description = "letters and digits")]
    public void KeyIdentifier_WellFormedKey_IsValid(string value)
    {
        KeyIdentifier.IsValid(value).Should().BeTrue();
    }

    [TestCase(null, Description = "null")]
    [TestCase("", Description = "empty")]
    [TestCase("Agent_key", Description = "uppercase")]
    [TestCase("1key", Description = "digit first")]
    [TestCase("_key", Description = "leading underscore")]
    [TestCase("key_", Description = "trailing underscore")]
    [TestCase("agent__key", Description = "doubled underscore")]
    [TestCase("agent-key", Description = "hyphen")]
    [TestCase("agent_api-key", Description = "both separators")]
    [TestCase("agent.key", Description = "dot")]
    public void KeyIdentifier_MalformedKey_IsNotValid(string? value)
    {
        KeyIdentifier.IsValid(value).Should().BeFalse();
    }

    [Test]
    public void IsValid_LookalikeLetterFromAnotherAlphabet_IsNotValid()
    {
        NameIdentifier.IsValid($"s{CyrillicO}und-fx").Should().BeFalse();
        KeyIdentifier.IsValid($"s{CyrillicO}und_fx").Should().BeFalse();
    }
}
