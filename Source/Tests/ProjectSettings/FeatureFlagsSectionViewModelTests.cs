using Celbridge.Commands;
using Celbridge.ProjectSettings.ViewModels;
using Celbridge.Projects;
using Celbridge.Projects.Services;
using Celbridge.Settings;
using Celbridge.Workspace;
using Microsoft.Extensions.Localization;

namespace Celbridge.Tests.ProjectSettings;

/// <summary>
/// Covers what the Features section shows and writes. Each toggle shows the project file's entry. Enabling a flag
/// writes the entry as true, and disabling the flag removes the entry.
/// </summary>
[TestFixture]
public class FeatureFlagsSectionViewModelTests
{
    private ProjectSettingsContext _context = null!;

    [SetUp]
    public void Setup()
    {
        _context = new ProjectSettingsContext(
            Substitute.For<IWorkspaceWrapper>(),
            Substitute.For<IProjectService>(),
            Substitute.For<ICommandService>(),
            () => { });
    }

    [Test]
    public void Load_EachToggleShowsTheProjectsEntry()
    {
        var section = CreateSection(new Dictionary<string, bool>
        {
            [FeatureFlagCatalog.NoteEditor.Name] = true,
            [FeatureFlagCatalog.Python.Name] = false
        });

        section.Load();

        FindFlag(section, FeatureFlagCatalog.NoteEditor).Enabled.Should().BeTrue("the project file enables the flag");
        FindFlag(section, FeatureFlagCatalog.Python).Enabled.Should().BeFalse("the project file's entry says false");
        FindFlag(section, FeatureFlagCatalog.Consoles).Enabled
            .Should().BeFalse("the project file has no entry for the flag");
    }

    [Test]
    public void EnablingAFlag_WritesTheEntryAsTrue()
    {
        var section = CreateSection(new Dictionary<string, bool>());
        section.Load();

        FindFlag(section, FeatureFlagCatalog.Consoles).Enabled = true;

        var features = _context.Draft!.ToConfig().Features;
        features.Should().ContainKey(FeatureFlagCatalog.Consoles.Name)
            .WhoseValue.Should().BeTrue();
    }

    [Test]
    public void DisablingAFlag_RemovesTheEntry()
    {
        var section = CreateSection(new Dictionary<string, bool>
        {
            [FeatureFlagCatalog.Consoles.Name] = true
        });
        section.Load();

        FindFlag(section, FeatureFlagCatalog.Consoles).Enabled = false;

        var features = _context.Draft!.ToConfig().Features;
        features.Should().NotContainKey(FeatureFlagCatalog.Consoles.Name);
    }

    private FeatureFlagsSectionViewModel CreateSection(Dictionary<string, bool> projectFeatures)
    {
        var config = new ProjectConfig
        {
            Features = projectFeatures
        };
        _context.Draft = new ProjectConfigDraft(config);

        // The localizer returns each key as the text, so a test finds a flag by the flag's title key.
        var stringLocalizer = Substitute.For<IStringLocalizer>();
        stringLocalizer[Arg.Any<string>()].Returns(call => new LocalizedString((string)call[0], (string)call[0]));

        return new FeatureFlagsSectionViewModel(_context, stringLocalizer);
    }

    private static FeatureFlagItemViewModel FindFlag(FeatureFlagsSectionViewModel section, FeatureFlagDescriptor flag)
    {
        var titleKey = flag.TitleKey;

        return section.Groups
            .SelectMany(group => group.Flags)
            .Single(item => item.Title == titleKey);
    }
}
