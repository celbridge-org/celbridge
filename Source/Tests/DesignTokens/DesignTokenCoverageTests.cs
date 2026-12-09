using System.Text.RegularExpressions;
using Celbridge.DesignTokens;
using Celbridge.Tests.Architecture;

namespace Celbridge.Tests.DesignTokens;

/// <summary>
/// The design tokens are generated from one source into a XAML dictionary and a CSS sheet, so the two
/// cannot hold different values. What they can still do is drift apart from the code that uses them: a
/// token renamed or deleted in the source leaves references behind on either side, and the CSS names are
/// a contract that packages outside this repository are written against. These tests hold both ends. They also
/// check the XAML resource keys that code reads by name. The tokens, a XAML file or WinUI declares the key of each
/// constant in XamlResourceKeys. Code names each key with its constant. Only the tokens divide a size by the page
/// zoom, so the web pages take each size that matches the native chrome from one place.
/// </summary>
[TestFixture]
public class DesignTokenCoverageTests
{
    private static readonly Regex CssReferenceRegex =
        new(@"var\(\s*(--cel-[a-z0-9-]+)", RegexOptions.Compiled);

    private static readonly Regex XamlReferenceRegex =
        new(@"\{ThemeResource\s+(\w+)\}", RegexOptions.Compiled);

    // A call that reads a brush in its element's theme, capturing the call's arguments.
    private static readonly Regex ThemeBrushCallRegex =
        new(@"DesignTokenBrushes\.Get\(([^)]*)\)", RegexOptions.Compiled);

    // The key a call passes after the element, as a XamlResourceKeys constant.
    private static readonly Regex KeyConstantArgumentRegex =
        new(@",\s*XamlResourceKeys\.(\w+)\s*$", RegexOptions.Compiled);

    // A lookup of a XAML resource that names its key with a string literal. The pattern covers a lookup through a
    // Resources property and a call to DesignTokenBrushes. A field named like _utilityResources is not a match.
    private static readonly Regex LiteralResourceKeyRegex =
        new(@"(\bResources\s*\[\s*""\w+""|\bResources\.(?:TryGetValue|ContainsKey)\(\s*""\w+""|DesignTokenBrushes\.Get\([^,()]+,\s*""\w+"")", RegexOptions.Compiled);

    // A constant of XamlResourceKeys, capturing the constant's name and the expression that sets the value.
    private static readonly Regex KeyConstantRegex =
        new(@"public\s+const\s+string\s+(\w+)\s*=\s*([^;]+);", RegexOptions.Compiled);

    private static readonly Regex XamlKeyDeclarationRegex =
        new(@"x:Key=""(\w+)""", RegexOptions.Compiled);

    private static readonly string[] StyleFileExtensions =
    [
        "*.css",
        "*.js",
        "*.html"
    ];

    private static readonly string[] NativeFileExtensions =
    [
        "*.xaml",
        "*.cs"
    ];

    // Tokens deliberately declared with nothing in this repository using them, each because a package
    // author still needs the name even though no host surface draws with it.
    private static readonly string[] TokensWithoutHostConsumer =
    [
        // The regular weight is the CSS default, so no host rule declares it, but a package setting a
        // weight explicitly needs a name for the other end of the pair.
        "--cel-font-weight-regular",
        // No host surface rounds a card yet. It pairs with --cel-radius-control.
        "--cel-radius-card",
        // The document floor. The host composes its own minimums from the matching values in
        // WorkspaceConstants; the web names carry the same floor for a document sizing itself against it.
        "--cel-document-min-width",
        "--cel-document-min-height",
        // The workspace rail drops a selected button to this tone while its panel is unfocused, drawn from
        // ButtonActiveBackgroundBrush. An editor's own rail deliberately holds its accent fill for as long as
        // the surface is open, so nothing on the web side takes the tone.
        "--cel-button-active-bg",
        // Every host command icon is the medium step. The larger name stays for a package whose surface
        // wants a more prominent glyph than the host chrome uses.
        "--cel-icon-size-large",
        // No web surface carries a panel title of its own: a document tab names its document, and a
        // settings surface takes its name from the section showing. The name carries the native
        // PanelHeader height for a package whose panel does have one to line up.
        "--cel-panel-header-height",
        // The width at which the section switcher stacks its nav above its content. The switcher reads it
        // with getComputedStyle rather than through var(), which is the only form the scan matches.
        "--cel-section-stack-threshold",
        // The width below which an editor's rail stacks across the top of its content. The console reads
        // it with getComputedStyle, which the scan does not match.
        "--cel-rail-stack-threshold",
        // The inset a native settings panel keeps between its edge and its scrolling content. No web
        // surface takes it: a settings surface is inset from its holder by --cel-settings-inset, and the
        // inset within a section is --cel-section-inset. The name carries the native value for a package
        // whose own panel scrolls its content the same way.
        "--cel-panel-inset"
    ];

    // WinUI keys the chrome reads directly, each for a role the palette has nothing of its own to say
    // about. Everything else has to resolve to a token, which is what stops a native control quietly
    // reintroducing a colour the palette does not choose. A key naming a style or a metric rather than a
    // colour sits here too, since the palette holds neither.
    private static readonly string[] WinUiKeysReadDirectly =
    [
        "AccentButtonStyle",
        "ApplicationPageBackgroundThemeBrush",
        "DefaultButtonStyle",
        "DefaultContentDialogStyle",
        "LayerFillColorDefaultBrush",
        "OverlayCornerRadius",
        "SubtleFillColorSecondaryBrush",
        "SubtleFillColorTertiaryBrush",
        "SubtleFillColorTransparentBrush",
        "SurfaceStrokeColorFlyoutBrush",
        "SystemFillColorCautionBrush",
        "SystemFillColorCriticalBrush",
        "SystemFillColorSuccessBrush",
        "TextFillColorPrimaryBrush",
        "TextFillColorSecondaryBrush"
    ];

    // The CSS names packages outside this repository are written against. Renaming or removing one breaks
    // those packages, so it has to be a deliberate edit here rather than a side effect of a source change.
    private static readonly string[] PublishedTokenNames =
    [
        "--cel-accent",
        "--cel-accent-contrast",
        "--cel-accent-hover",
        "--cel-accent-pressed",
        "--cel-accent-text",
        "--cel-button-active-bg",
        "--cel-button-hover-bg",
        "--cel-caution",
        "--cel-chrome-bg",
        "--cel-content-bg",
        "--cel-control-bg",
        "--cel-control-border",
        "--cel-control-hover-bg",
        "--cel-divider",
        "--cel-divider-subtle",
        "--cel-document-min-height",
        "--cel-document-min-width",
        "--cel-error-text",
        "--cel-expander-content-bg",
        "--cel-expander-header-bg",
        "--cel-font-mono",
        "--cel-font-size-base",
        "--cel-font-size-heading",
        "--cel-font-size-small",
        "--cel-font-ui",
        "--cel-font-weight-regular",
        "--cel-font-weight-strong",
        "--cel-gutter",
        "--cel-icon-button-size",
        "--cel-icon-size-large",
        "--cel-icon-size-medium",
        "--cel-icon-size-small",
        "--cel-info-bar-border",
        "--cel-info-bar-error-bg",
        "--cel-info-bar-error-icon",
        "--cel-info-bar-icon-glyph",
        "--cel-info-bar-informational-bg",
        "--cel-info-bar-success-bg",
        "--cel-info-bar-success-icon",
        "--cel-info-bar-warning-bg",
        "--cel-info-bar-warning-icon",
        "--cel-page-zoom",
        "--cel-panel-edge",
        "--cel-panel-header-height",
        "--cel-panel-inset",
        "--cel-radius-button",
        "--cel-radius-card",
        "--cel-radius-control",
        "--cel-radius-panel",
        "--cel-rail-button-size",
        "--cel-rail-item-size",
        "--cel-rail-stack-threshold",
        "--cel-rail-width",
        "--cel-section-footer-gap",
        "--cel-section-inset",
        "--cel-section-nav-width",
        "--cel-section-row-gap",
        "--cel-section-row-padding",
        "--cel-section-stack-threshold",
        "--cel-selection-bg",
        "--cel-settings-inset",
        "--cel-splitter-width",
        "--cel-text-primary",
        "--cel-text-secondary",
        "--cel-toolbar-gap",
        "--cel-toolbar-group-gap",
        "--cel-toolbar-padding",
        "--cel-toolbar-separator-height",
        "--cel-warning-text"
    ];

    [Test]
    public void EveryCssTokenReference_ResolvesToADeclaredToken()
    {
        var source = LoadTokenSource();

        var declaredNames = source.Tokens
            .Where(token => token.EmitsCss)
            .Select(token => token.CssPropertyName!)
            .ToHashSet();

        var sourceFolder = ArchitectureHelpers.FindSourceFolder();
        var references = FindReferences(sourceFolder, StyleFileExtensions, CssReferenceRegex);

        references.Should().NotBeEmpty("the source tree styles its web surfaces with the design tokens");

        // The example packages use the published names. A token removed from the source must not leave a reference
        // behind in them.
        var examplesFolder = Path.Combine(Path.GetDirectoryName(sourceFolder)!, "examples");
        var exampleReferences = FindReferences(examplesFolder, StyleFileExtensions, CssReferenceRegex);

        exampleReferences.Should().NotBeEmpty("the example packages style their editors with the design tokens");

        var failures = references
            .Concat(exampleReferences)
            .Where(reference => !declaredNames.Contains(reference.Name))
            .Select(reference => $"{reference.Name} referenced in {reference.RelativePath} is not declared in DesignTokens.json")
            .ToList();

        failures.Should().BeEmpty(string.Join(Environment.NewLine, failures));
    }

    [Test]
    public void EveryXamlThemeReference_ResolvesToATokenOrAnAllowedWinUiKey()
    {
        var source = LoadTokenSource();

        var declaredNames = source.Tokens
            .Where(token => token.EmitsXaml)
            .SelectMany(token => token.XamlAliases
                .Concat(token.XamlColorAliases)
                .Append(token.XamlColorKey)
                .Append(token.XamlBrushKey))
            .OfType<string>()
            .ToHashSet();

        var references = FindReferences(ArchitectureHelpers.FindSourceFolder(), ["*.xaml"], XamlReferenceRegex);

        references.Should().NotBeEmpty("the source tree paints its native chrome with the design tokens");

        var failures = references
            .Where(reference => !declaredNames.Contains(reference.Name))
            .Where(reference => !WinUiKeysReadDirectly.Contains(reference.Name))
            .Select(reference => $"{reference.Name} referenced in {reference.RelativePath} is neither declared in DesignTokens.json nor listed in WinUiKeysReadDirectly")
            .ToList();

        failures.Should().BeEmpty(string.Join(Environment.NewLine, failures));
    }

    [Test]
    public void NoNativeSource_ReadsTheOperatingSystemAccent()
    {
        var sourceFolder = ArchitectureHelpers.FindSourceFolder();
        var testsFolder = Path.Combine(sourceFolder, "Tests");

        var offenders = new List<string>();

        foreach (var filePath in EnumerateSourceFiles(sourceFolder, NativeFileExtensions))
        {
            if (filePath.StartsWith(testsFolder, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // The generated dictionary declares the ramp, which is what stops the operating system
            // supplying it, rather than a surface reading it.
            if (Path.GetFileName(filePath) == "ColorTokens.xaml")
            {
                continue;
            }

            var content = ArchitectureHelpers.ReadSourceFile(filePath);

            if (content.Contains("SystemAccentColor", StringComparison.Ordinal))
            {
                offenders.Add(Path.GetRelativePath(sourceFolder, filePath));
            }
        }

        offenders.Should().BeEmpty(
            "the accent is the application's own, so a surface reading SystemAccentColor would follow the "
            + "operating system setting instead: " + string.Join(", ", offenders));
    }

    [Test]
    public void EveryCssToken_HasAConsumer()
    {
        var source = LoadTokenSource();

        var sourceFolder = ArchitectureHelpers.FindSourceFolder();

        var referencedNames = FindReferences(sourceFolder, StyleFileExtensions, CssReferenceRegex)
            .Select(reference => reference.Name)
            .ToHashSet();

        var unused = source.Tokens
            .Where(token => token.EmitsCss)
            .Select(token => token.CssPropertyName!)
            // A token declaring a plain CSS property rather than a custom property, such as color-scheme,
            // is read by the engine itself and is never named by a var() reference.
            .Where(name => name.StartsWith("--", StringComparison.Ordinal))
            .Where(name => !referencedNames.Contains(name))
            .Where(name => !TokensWithoutHostConsumer.Contains(name))
            .ToList();

        unused.Should().BeEmpty(
            "a token nothing uses outlives the tone it names while staying in the published contract, so "
            + "give it a consumer, remove it, or list it in TokensWithoutHostConsumer: "
            + string.Join(", ", unused));
    }

    [Test]
    public void EveryXamlToken_HasAConsumer()
    {
        var source = LoadTokenSource();

        var xamlTokens = source.Tokens
            .Where(token => token.EmitsXaml)
            .ToList();

        // A colour exists to feed its brush, so a token counts as used when either name is referenced.
        var candidateNames = xamlTokens
            .SelectMany(token => new[] { token.XamlColorKey, token.XamlBrushKey })
            .OfType<string>()
            .ToList();

        var namesInUse = FindNamesInUse(candidateNames);

        var unused = xamlTokens
            .Where(token => token.XamlAliases.Count == 0)
            .Where(token => token.XamlColorAliases.Count == 0)
            .Where(token => !namesInUse.Contains(token.XamlColorKey!))
            .Where(token => token.XamlBrushKey is null || !namesInUse.Contains(token.XamlBrushKey))
            .Select(token => token.XamlBrushKey ?? token.XamlColorKey!)
            .ToList();

        unused.Should().BeEmpty(
            "a colour or brush nothing paints with is dead weight in the theme dictionaries, so give it a "
            + "consumer, redirect a control key onto it, or drop the token's XAML target: "
            + string.Join(", ", unused));
    }

    [Test]
    public void ThePublishedTokenSet_MatchesTheContract()
    {
        var source = LoadTokenSource();

        var publishedNames = source.Tokens
            .Where(token => token.Published)
            .Select(token => token.CssPropertyName!)
            .OrderBy(name => name, StringComparer.Ordinal);

        publishedNames.Should().Equal(
            PublishedTokenNames,
            "a published token is part of the contribution contract, so adding, renaming or removing one "
            + "has to be matched here");
    }

    [Test]
    public void OnlyTheTokens_DivideByThePageZoom()
    {
        var sourceFolder = ArchitectureHelpers.FindSourceFolder();
        var repositoryFolder = Path.GetDirectoryName(sourceFolder)!;

        // The generated token sheet, the one file that may divide a size by --cel-page-zoom.
        var tokenSheetPath = Path.GetRelativePath(
            repositoryFolder,
            Path.Combine(sourceFolder, "Core", "Celbridge.WebHost", "Web", "celbridge-client", "celbridge-tokens.css"));

        var failures = FindReferences(sourceFolder, StyleFileExtensions, CssReferenceRegex)
            .Where(reference => reference.Name == "--cel-page-zoom" && reference.RelativePath != tokenSheetPath)
            .Select(reference => $"{reference.RelativePath} reads --cel-page-zoom")
            .ToList();

        failures.Should().BeEmpty(
            "a size that has to match the native chrome is a token in DesignTokens.json, which divides it by the page zoom: "
            + string.Join(Environment.NewLine, failures));
    }

    [Test]
    public void TheSectionSwitcherStackFallback_MatchesItsToken()
    {
        AssertFallbackMatchesToken(
            "--cel-section-stack-threshold",
            ["Core", "Celbridge.WebHost", "Web", "celbridge-client", "ui", "section-switcher.js"],
            @"STACK_THRESHOLD_FALLBACK = (\d+)");
    }

    [Test]
    public void TheConsoleRailStackFallback_MatchesItsToken()
    {
        AssertFallbackMatchesToken(
            "--cel-rail-stack-threshold",
            ["Workspace", "Celbridge.Console", "Web", "Console", "console.js"],
            @"RAIL_STACK_FALLBACK = (\d+)");
    }

    private static void AssertFallbackMatchesToken(
        string cssPropertyName,
        string[] modulePathSegments,
        string fallbackPattern)
    {
        var source = LoadTokenSource();

        var thresholdToken = source.Tokens
            .Single(candidate => candidate.CssPropertyName == cssPropertyName);

        var declaredValue = thresholdToken.ThemeInvariantValue;
        declaredValue.Should().NotBeNull($"{cssPropertyName} is one width in both themes");

        var sourceFolder = ArchitectureHelpers.FindSourceFolder();
        var modulePath = Path.Combine(sourceFolder, Path.Combine(modulePathSegments));

        var fallback = Regex.Match(
            ArchitectureHelpers.ReadSourceFile(modulePath),
            fallbackPattern);

        fallback.Success.Should().BeTrue(
            $"the module resolving {cssPropertyName} carries a fallback for a page served without the "
            + "generated stylesheet");

        $"{fallback.Groups[1].Value}px".Should().Be(
            declaredValue,
            $"the fallback stands in for {cssPropertyName} on a page that cannot read it, so the two are "
            + "one number written twice and would otherwise drift apart silently");
    }

    [Test]
    public void EveryBrushReadInCode_IsATokenBrush()
    {
        var source = LoadTokenSource();

        var brushKeys = source.Tokens
            .Select(token => token.XamlBrushKey)
            .OfType<string>()
            .ToHashSet();

        var calls = FindReferences(ArchitectureHelpers.FindSourceFolder(), ["*.cs"], ThemeBrushCallRegex);

        calls.Should().NotBeEmpty("code reads the accent and divider brushes in its element's theme");

        var failures = new List<string>();
        foreach (var call in calls)
        {
            var keyMatch = KeyConstantArgumentRegex.Match(call.Name);
            if (!keyMatch.Success)
            {
                failures.Add($"A call in {call.RelativePath} passes its key as something other than a XamlResourceKeys constant, so this test cannot check the key");
                continue;
            }

            var key = keyMatch.Groups[1].Value;
            if (!brushKeys.Contains(key))
            {
                failures.Add($"{key} read in {call.RelativePath} is not a brush declared in DesignTokens.json");
            }
        }

        failures.Should().BeEmpty(string.Join(Environment.NewLine, failures));
    }

    [Test]
    public void EveryXamlResourceKey_IsItsOwnNameAndIsDeclared()
    {
        var source = LoadTokenSource();
        var sourceFolder = ArchitectureHelpers.FindSourceFolder();

        var xamlDeclarations = FindReferences(sourceFolder, ["*.xaml"], XamlKeyDeclarationRegex)
            .Select(reference => reference.Name);

        var declaredKeys = source.Tokens
            .SelectMany(token => token.XamlAliases
                .Concat(token.XamlColorAliases)
                .Append(token.XamlColorKey)
                .Append(token.XamlBrushKey))
            .OfType<string>()
            .Concat(WinUiKeysReadDirectly)
            .Concat(xamlDeclarations)
            .ToHashSet();

        var constants = ReadKeyConstants();

        constants.Should().NotBeEmpty("code reads XAML resources through XamlResourceKeys");

        var failures = new List<string>();
        foreach (var (name, value) in constants)
        {
            if (value != $"nameof({name})")
            {
                failures.Add($"XamlResourceKeys.{name} is {value}, not nameof({name})");
            }

            if (!declaredKeys.Contains(name))
            {
                failures.Add($"XamlResourceKeys.{name} names no key that DesignTokens.json, a XAML file or WinUiKeysReadDirectly declares");
            }
        }

        failures.Should().BeEmpty(string.Join(Environment.NewLine, failures));
    }

    [Test]
    public void CodeNamesEachXamlResourceKey_WithItsConstant()
    {
        var sourceFolder = ArchitectureHelpers.FindSourceFolder();
        var repositoryFolder = Path.GetDirectoryName(sourceFolder)!;
        var testsPrefix = Path.GetRelativePath(repositoryFolder, Path.Combine(sourceFolder, "Tests")) + Path.DirectorySeparatorChar;

        var failures = FindReferences(sourceFolder, ["*.cs"], LiteralResourceKeyRegex)
            .Where(reference => !reference.RelativePath.StartsWith(testsPrefix, StringComparison.Ordinal))
            .Select(reference => $"{reference.RelativePath} names a XAML resource key with a string literal: {reference.Name}")
            .ToList();

        failures.Should().BeEmpty(
            "code names each XAML resource key with its XamlResourceKeys constant: " + string.Join(Environment.NewLine, failures));
    }

    // Reads the name and the value expression of each constant in XamlResourceKeys.
    private static IReadOnlyList<(string Name, string Value)> ReadKeyConstants()
    {
        var sourceFolder = ArchitectureHelpers.FindSourceFolder();
        var keysPath = Path.Combine(sourceFolder, "Core", "Celbridge.UserInterface", "Helpers", "XamlResourceKeys.cs");
        File.Exists(keysPath).Should().BeTrue($"XamlResourceKeys should be at {keysPath}");

        var content = ArchitectureHelpers.ReadSourceFile(keysPath);

        return KeyConstantRegex.Matches(content)
            .Select(match => (match.Groups[1].Value, match.Groups[2].Value.Trim()))
            .ToList();
    }

    private static DesignTokenSource LoadTokenSource()
    {
        var sourceFolder = ArchitectureHelpers.FindSourceFolder();
        sourceFolder.Should().NotBeEmpty("the tests locate the repository by walking up to Celbridge.slnx");

        var tokenSourcePath = Path.Combine(sourceFolder, "Core", "Celbridge.DesignTokens", "DesignTokens.json");
        File.Exists(tokenSourcePath).Should().BeTrue($"the token source should be at {tokenSourcePath}");

        return DesignTokenSourceLoader.LoadFromFile(tokenSourcePath);
    }

    // Finds the references in the files under the folder. Each reference names its file relative to the repository.
    private static IReadOnlyList<TokenReference> FindReferences(
        string folder,
        string[] searchPatterns,
        Regex referenceRegex)
    {
        var repositoryFolder = Path.GetDirectoryName(ArchitectureHelpers.FindSourceFolder())!;
        var references = new List<TokenReference>();

        foreach (var filePath in EnumerateSourceFiles(folder, searchPatterns))
        {
            var relativePath = Path.GetRelativePath(repositoryFolder, filePath);
            var content = ArchitectureHelpers.ReadSourceFile(filePath);

            foreach (Match match in referenceRegex.Matches(content))
            {
                references.Add(new TokenReference(match.Groups[1].Value, relativePath));
            }
        }

        return references;
    }

    // Reports which of the candidate names appear in the native sources, reading only until every name has
    // been accounted for. The generated dictionary declares all of them, and the Tests project names them
    // in its own assertions, so neither counts as a consumer.
    private static IReadOnlySet<string> FindNamesInUse(IReadOnlyList<string> candidateNames)
    {
        var sourceFolder = ArchitectureHelpers.FindSourceFolder();
        var testsFolder = Path.Combine(sourceFolder, "Tests");
        var namesInUse = new HashSet<string>(StringComparer.Ordinal);
        var remainingNames = new List<string>(candidateNames);

        foreach (var filePath in EnumerateSourceFiles(sourceFolder, NativeFileExtensions))
        {
            if (remainingNames.Count == 0)
            {
                break;
            }

            if (Path.GetFileName(filePath) == "ColorTokens.xaml")
            {
                continue;
            }

            if (filePath.StartsWith(testsFolder, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var content = ArchitectureHelpers.ReadSourceFile(filePath);

            remainingNames.RemoveAll(name =>
            {
                if (!content.Contains(name, StringComparison.Ordinal))
                {
                    return false;
                }

                namesInUse.Add(name);

                return true;
            });
        }

        return namesInUse;
    }

    // Walks the tree a folder at a time so build output, dependency caches, and per-project runtime data
    // are pruned rather than enumerated. Each carries copies of the web assets, and a dot folder can carry
    // a whole bundled Python install, all of which would be scanned as if they were sources.
    private static IEnumerable<string> EnumerateSourceFiles(string folder, string[] searchPatterns)
    {
        foreach (var searchPattern in searchPatterns)
        {
            foreach (var filePath in Directory.EnumerateFiles(folder, searchPattern))
            {
                yield return filePath;
            }
        }

        foreach (var subFolder in Directory.EnumerateDirectories(folder))
        {
            var folderName = Path.GetFileName(subFolder);
            if (folderName.StartsWith('.') ||
                folderName is "bin" or "obj" or "node_modules")
            {
                continue;
            }

            foreach (var filePath in EnumerateSourceFiles(subFolder, searchPatterns))
            {
                yield return filePath;
            }
        }
    }

    private sealed record TokenReference(string Name, string RelativePath);
}
