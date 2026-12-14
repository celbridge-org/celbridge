using Celbridge.Documents.Helpers;
using Celbridge.UserInterface;
using Celbridge.UserInterface.Helpers;
using Celbridge.UserInterface.Services;

namespace Celbridge.Tests.Documents;

[TestFixture]
public class DocumentIconResolverTests
{
    private IconService _iconService = null!;

    [SetUp]
    public void SetUp()
    {
        _iconService = new IconService();
    }

    [Test]
    public void Resolve_GivesTheIconName_AndTheColorTheTabDrawsInEachTheme()
    {
        SetExtensionIcons(new Dictionary<string, IconDefinition>
        {
            [".acmescene"] = CreateIcon("bs-boxes", "#02303A"),
        });

        var icon = DocumentIconResolver.Resolve(_iconService, "level.acmescene");

        icon.Should().NotBeNull();
        icon!.Name.Should().Be("bs-boxes");

        // The tab draws the icon in the legible color for its theme, which differs between the two themes.
        var expectedLight = IconColorLegibility.Normalize("#02303A", darkBackground: false).ToLowerInvariant();
        var expectedDark = IconColorLegibility.Normalize("#02303A", darkBackground: true).ToLowerInvariant();
        icon.LightColor.Should().Be(expectedLight);
        icon.DarkColor.Should().Be(expectedDark);
        icon.LightColor.Should().NotBe(icon.DarkColor);
    }

    [Test]
    public void Resolve_GivesEachExtensionItsOwnIcon()
    {
        SetExtensionIcons(new Dictionary<string, IconDefinition>
        {
            [".acmescene"] = CreateIcon("bs-boxes", "#4A90D9"),
            [".acmemodel"] = CreateIcon("bs-box", "#D98A4A"),
        });

        var sceneIcon = DocumentIconResolver.Resolve(_iconService, "level.acmescene");
        var modelIcon = DocumentIconResolver.Resolve(_iconService, "level.acmemodel");

        sceneIcon!.Name.Should().Be("bs-boxes");
        modelIcon!.Name.Should().Be("bs-box");
    }

    [Test]
    public void Resolve_ReturnsNull_WhenTheTabShowsTheDefaultIcon()
    {
        SetExtensionIcons(new Dictionary<string, IconDefinition>());

        DocumentIconResolver.Resolve(_iconService, "notes.acmeunknown").Should().BeNull();
    }

    [Test]
    public void Resolve_MovesAnAlphaToTheEndOfTheColor()
    {
        SetExtensionIcons(new Dictionary<string, IconDefinition>
        {
            [".acmescene"] = CreateIcon("bs-boxes", "#80A9A9A9"),
        });

        var icon = DocumentIconResolver.Resolve(_iconService, "level.acmescene");

        // A mid grey is already in the dark theme's band, so only the alpha moves. CSS reads "#RRGGBBAA".
        icon!.DarkColor.Should().Be("#a9a9a980");
    }

    private IconDefinition CreateIcon(string iconName, string colorHex)
    {
        var createResult = _iconService.CreateIcon(iconName, colorHex);
        createResult.IsSuccess.Should().BeTrue();

        return createResult.Value;
    }

    private void SetExtensionIcons(Dictionary<string, IconDefinition> extensionIcons)
    {
        _iconService.SetFileIconOverrides(extensionIcons, new Dictionary<string, IconDefinition>());
    }
}
