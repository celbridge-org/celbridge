using Celbridge.ProjectSettings.ViewModels;

namespace Celbridge.Tests.ProjectSettings;

/// <summary>
/// Covers how a feature flag toggle shows the project's entry, and reports each switch to the section, which writes
/// the project file.
/// </summary>
[TestFixture]
public class FeatureFlagItemViewModelTests
{
    private readonly List<(string FlagName, bool Enabled)> _writes = new();

    [SetUp]
    public void SetUp()
    {
        _writes.Clear();
    }

    private FeatureFlagItemViewModel CreateFlag(bool enabled)
    {
        var info = new FeatureFlagItemInfo
        {
            FlagName = "sample-flag",
            Title = "Sample",
            Description = "A sample flag.",
            Enabled = enabled,
        };

        return new FeatureFlagItemViewModel(info, (flagName, value) => _writes.Add((flagName, value)));
    }

    [Test]
    public void Enabled_FollowsTheProjectsEntry()
    {
        var enabled = CreateFlag(enabled: true);
        var disabled = CreateFlag(enabled: false);

        enabled.Enabled.Should().BeTrue();
        disabled.Enabled.Should().BeFalse();
    }

    [Test]
    public void Loading_WritesNothing()
    {
        CreateFlag(enabled: true);
        CreateFlag(enabled: false);

        _writes.Should().BeEmpty("opening the section must not rewrite the project's features table");
    }

    [Test]
    public void Enabling_ReportsTrue()
    {
        var flag = CreateFlag(enabled: false);

        flag.Enabled = true;

        _writes.Should().ContainSingle().Which.Should().Be(("sample-flag", true));
    }

    [Test]
    public void Disabling_ReportsFalse()
    {
        var flag = CreateFlag(enabled: true);

        flag.Enabled = false;

        _writes.Should().ContainSingle().Which.Should().Be(("sample-flag", false));
    }
}
