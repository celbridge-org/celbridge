using Celbridge.Messaging;
using Celbridge.Messaging.Services;
using Celbridge.Settings;
using Celbridge.Settings.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Celbridge.Tests.Settings;

/// <summary>
/// Covers how FeatureFlags resolves a flag from the loaded project's features table, and the messages it sends.
/// </summary>
[TestFixture]
public class FeatureFlagsTests
{
    // A flag the catalog does not declare.
    private static readonly FeatureFlagDescriptor UnknownFlag = new("unknown-feature", string.Empty, string.Empty);

    private IMessengerService _messengerService = null!;
    private FeatureFlags _featureFlags = null!;

    [SetUp]
    public void Setup()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IMessengerService, MessengerService>();
        var serviceProvider = services.BuildServiceProvider();

        _messengerService = serviceProvider.GetRequiredService<IMessengerService>();
        _featureFlags = new FeatureFlags(_messengerService);
    }

    [Test]
    public void IsEnabled_WithNoProjectFeatures_IsOff()
    {
        _featureFlags.IsEnabled(FeatureFlagCatalog.Consoles).Should().BeFalse("a flag without an entry is off");
        _featureFlags.IsEnabled(UnknownFlag).Should().BeFalse();
    }

    [Test]
    public void ApplyProjectFeatures_AnEntryThatIsTrue_TurnsTheFlagOn()
    {
        var projectFeatures = new Dictionary<string, bool>
        {
            ["note-editor"] = true
        };

        _featureFlags.ApplyProjectFeatures(projectFeatures);

        _featureFlags.IsEnabled(FeatureFlagCatalog.NoteEditor).Should().BeTrue();
    }

    [Test]
    public void ApplyProjectFeatures_AnEntryThatIsFalse_LeavesTheFlagOff()
    {
        var projectFeatures = new Dictionary<string, bool>
        {
            ["note-editor"] = false
        };

        _featureFlags.ApplyProjectFeatures(projectFeatures);

        _featureFlags.IsEnabled(FeatureFlagCatalog.NoteEditor).Should().BeFalse();
    }

    [Test]
    public void ApplyProjectFeatures_AFlagWithNoEntry_StaysOff()
    {
        var projectFeatures = new Dictionary<string, bool>
        {
            ["note-editor"] = true
        };

        _featureFlags.ApplyProjectFeatures(projectFeatures);

        _featureFlags.IsEnabled(FeatureFlagCatalog.Consoles).Should().BeFalse();
        _featureFlags.IsEnabled(UnknownFlag).Should().BeFalse();
    }

    [Test]
    public void ClearProjectFeatures_TurnsEveryFlagOff()
    {
        var projectFeatures = new Dictionary<string, bool>
        {
            ["note-editor"] = true,
            ["consoles"] = true
        };
        _featureFlags.ApplyProjectFeatures(projectFeatures);

        _featureFlags.ClearProjectFeatures();

        _featureFlags.IsEnabled(FeatureFlagCatalog.NoteEditor).Should().BeFalse();
        _featureFlags.IsEnabled(FeatureFlagCatalog.Consoles).Should().BeFalse();
    }

    [Test]
    public void TurnOffAllFeatures_TurnsOffTheProjectsFeatures()
    {
        var projectFeatures = new Dictionary<string, bool>
        {
            ["note-editor"] = true
        };
        _featureFlags.ApplyProjectFeatures(projectFeatures);

        _featureFlags.TurnOffAllFeatures();

        _featureFlags.IsEnabled(FeatureFlagCatalog.NoteEditor).Should().BeFalse("the project turns the flag on");
    }

    [Test]
    public void ClearProjectFeatures_EndsTurnOffAllFeatures()
    {
        _featureFlags.TurnOffAllFeatures();
        _featureFlags.ClearProjectFeatures();

        var projectFeatures = new Dictionary<string, bool>
        {
            ["note-editor"] = true
        };
        _featureFlags.ApplyProjectFeatures(projectFeatures);

        _featureFlags.IsEnabled(FeatureFlagCatalog.NoteEditor).Should().BeTrue();
    }

    [Test]
    public void IsEnabledForProject_ReadsOnlyTheGivenFeatures()
    {
        var appliedFeatures = new Dictionary<string, bool>
        {
            ["consoles"] = true
        };
        _featureFlags.ApplyProjectFeatures(appliedFeatures);
        _featureFlags.TurnOffAllFeatures();

        var projectFeatures = new Dictionary<string, bool>
        {
            ["note-editor"] = true
        };

        _featureFlags.IsEnabledForProject(FeatureFlagCatalog.NoteEditor, projectFeatures).Should().BeTrue();
        _featureFlags.IsEnabledForProject(FeatureFlagCatalog.Consoles, projectFeatures).Should().BeFalse("the applied features play no part");
        _featureFlags.IsEnabledForProject(UnknownFlag, projectFeatures).Should().BeFalse();
    }

    [Test]
    public void ApplyProjectFeatures_SendsFeatureFlagsChangedMessage()
    {
        var messageReceived = false;
        var recipient = new object();
        _messengerService.Register<FeatureFlagsChangedMessage>(recipient, (r, m) => messageReceived = true);

        _featureFlags.ApplyProjectFeatures(new Dictionary<string, bool>());

        messageReceived.Should().BeTrue();
    }

    [Test]
    public void ClearProjectFeatures_SendsFeatureFlagsChangedMessage()
    {
        var messageReceived = false;
        var recipient = new object();
        _messengerService.Register<FeatureFlagsChangedMessage>(recipient, (r, m) => messageReceived = true);

        _featureFlags.ClearProjectFeatures();

        messageReceived.Should().BeTrue();
    }

    [Test]
    public void TurnOffAllFeatures_SendsFeatureFlagsChangedMessage()
    {
        var messageReceived = false;
        var recipient = new object();
        _messengerService.Register<FeatureFlagsChangedMessage>(recipient, (r, m) => messageReceived = true);

        _featureFlags.TurnOffAllFeatures();

        messageReceived.Should().BeTrue();
    }
}
