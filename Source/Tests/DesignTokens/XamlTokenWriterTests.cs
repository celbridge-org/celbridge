using System.Xml.Linq;
using Celbridge.DesignTokens;

namespace Celbridge.Tests.DesignTokens;

/// <summary>
/// Checks the shape of the generated XAML resource dictionary. The generated file stays out of the repository, so
/// only these tests see a change to its shape. Under high contrast, the shape leaves WinUI's control keys with WinUI's
/// own colors. Each palette brush contains the color value of the theme dictionary the brush sits in.
/// </summary>
[TestFixture]
public class XamlTokenWriterTests
{
    private static readonly XNamespace PresentationNamespace = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace XamlLanguageNamespace = "http://schemas.microsoft.com/winfx/2006/xaml";

    private const string ControlKey = "CheckBoxCheckGlyphForegroundChecked";
    private const string BrushKey = "AccentTextBrush";
    private const string LightValue = "#FF111111";
    private const string DarkValue = "#FF222222";

    [Test]
    public void ControlKeys_HaveAnEmptyHighContrastDictionary()
    {
        var root = WriteDictionary();

        var controlKeyDictionary = root
            .Element(PresentationNamespace + "ResourceDictionary.MergedDictionaries")?
            .Element(PresentationNamespace + "ResourceDictionary");
        controlKeyDictionary.Should().NotBeNull("the control keys sit in a nested dictionary of their own");

        var themes = controlKeyDictionary!
            .Element(PresentationNamespace + "ResourceDictionary.ThemeDictionaries")!
            .Elements(PresentationNamespace + "ResourceDictionary")
            .ToDictionary(KeyOf);

        themes.Keys.Should().BeEquivalentTo(["Light", "Dark", "HighContrast"]);

        AssertSingleBrush(themes["Light"], LightValue);
        AssertSingleBrush(themes["Dark"], DarkValue);

        themes["HighContrast"].Elements().Should().BeEmpty(
            "a lookup that misses the control keys' high contrast dictionary reaches WinUI's own high contrast colors");
    }

    [Test]
    public void ControlKeys_StayOutOfThePaletteDictionaries()
    {
        var root = WriteDictionary();

        var paletteThemes = root
            .Element(PresentationNamespace + "ResourceDictionary.ThemeDictionaries")!
            .Elements(PresentationNamespace + "ResourceDictionary")
            .ToList();

        paletteThemes.Select(KeyOf).Should().Equal("Light", "Dark");

        foreach (var theme in paletteThemes)
        {
            theme.Elements().Select(KeyOf).Should().NotContain(
                ControlKey,
                "the palette's theme dictionaries still answer under high contrast, so a control key in them would "
                + "replace WinUI's high contrast color");
        }
    }

    [Test]
    public void PaletteBrushes_HoldTheirThemesValue()
    {
        var root = WriteDictionary();

        var paletteThemes = root
            .Element(PresentationNamespace + "ResourceDictionary.ThemeDictionaries")!
            .Elements(PresentationNamespace + "ResourceDictionary")
            .ToDictionary(KeyOf);

        AssertPaletteBrush(paletteThemes["Light"], LightValue);
        AssertPaletteBrush(paletteThemes["Dark"], DarkValue);
    }

    private static XElement WriteDictionary()
    {
        var token = new DesignToken
        {
            Key = "accent-text",
            XamlColorKey = "AccentTextColor",
            XamlBrushKey = BrushKey,
            LightValue = LightValue,
            DarkValue = DarkValue,
            XamlAliases = [ControlKey]
        };

        var source = new DesignTokenSource
        {
            Groups = [new DesignTokenGroup { Tokens = [token] }]
        };

        var xaml = XamlTokenWriter.Write(source);
        return XDocument.Parse(xaml).Root!;
    }

    private static void AssertSingleBrush(XElement themeDictionary, string expectedColor)
    {
        var brushes = themeDictionary.Elements().ToList();
        brushes.Should().ContainSingle();

        var brush = brushes[0];
        brush.Name.Should().Be(PresentationNamespace + "SolidColorBrush");
        KeyOf(brush).Should().Be(ControlKey);
        ((string?)brush.Attribute("Color")).Should().Be(expectedColor);
    }

    private static void AssertPaletteBrush(XElement themeDictionary, string expectedColor)
    {
        var brush = themeDictionary
            .Elements(PresentationNamespace + "SolidColorBrush")
            .Single(element => KeyOf(element) == BrushKey);

        ((string?)brush.Attribute("Color")).Should().Be(
            expectedColor,
            "on Windows, a StaticResource reference to the color resolved against the application theme when code "
            + "read the brush first");
    }

    private static string KeyOf(XElement element)
    {
        return element.Attribute(XamlLanguageNamespace + "Key")?.Value ?? string.Empty;
    }
}
