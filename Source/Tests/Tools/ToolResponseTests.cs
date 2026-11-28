using Celbridge.Tools;
using Celbridge.WebHost;
using TextContentBlock = ModelContextProtocol.Protocol.TextContentBlock;

namespace Celbridge.Tests.Tools;

/// <summary>
/// Tests for ToolResponse — pins the category-helper messages, the length cap,
/// and the shape of error and success CallToolResults.
/// </summary>
[TestFixture]
public class ToolResponseTests
{
    // Success / Error

    [Test]
    public void Success_PutsTextInSingleBlock_AndIsNotMarkedAsError()
    {
        var result = ToolResponse.Success("payload");

        result.IsError.Should().NotBe(true);
        var text = ((TextContentBlock)result.Content!.Single()).Text;
        text.Should().Be("payload");
    }

    [Test]
    public void Error_MessageGoesIntoSingleBlock_AndIsMarkedAsError()
    {
        var result = ToolResponse.Error("webview_click requires a non-empty selector.");

        result.IsError.Should().BeTrue();
        var text = ((TextContentBlock)result.Content!.Single()).Text;
        text.Should().Be("webview_click requires a non-empty selector.");
    }

    [Test]
    public void Error_FromFailedResult_UsesMessageChain()
    {
        var failedResult = Result.Fail("Outer wrapper").WithErrors(Result.Fail("Inner cause"));

        var result = ToolResponse.Error(failedResult);

        result.IsError.Should().BeTrue();
        var text = ((TextContentBlock)result.Content!.Single()).Text;
        text.Should().Contain("Outer wrapper");
        text.Should().Contain("Inner cause");
    }

    [Test]
    public void Error_LongMessage_IsCappedWithEllipsis()
    {
        var longMessage = new string('a', 2_000);

        var result = ToolResponse.Error(longMessage);

        var text = ((TextContentBlock)result.Content!.Single()).Text;
        text.Length.Should().Be(1_000);
        text.Should().EndWith("...");
    }

    // Category helpers — each emits the error message in a single content block
    // and stashes the troubleshooter name in Meta for AgentResponseFilter to
    // consume.

    [Test]
    public void InvalidResourceKey_RendersTheBadKeyAndStashesTroubleshooterInMeta()
    {
        var result = ToolResponse.InvalidResourceKey("Bad\\Key");

        result.IsError.Should().BeTrue();
        var text = ((TextContentBlock)result.Content!.Single()).Text;
        text.Should().Be("Invalid resource key: 'Bad\\Key'.");
        result.Meta![ToolResponse.TroubleshooterMetaKey]!.GetValue<string>()
            .Should().Be("troubleshoot_resource_key");
    }

    [Test]
    public void DeveloperToolsDisabled_InSettings_NamesTheSetting()
    {
        var result = ToolResponse.DeveloperToolsDisabled(DeveloperToolsAvailability.DisabledInSettings);

        result.IsError.Should().BeTrue();
        var text = ((TextContentBlock)result.Content!.Single()).Text;
        text.Should().Be("The Developer Tools setting is disabled. Ask the user to enable Developer Tools in the Web section of Settings.");
        result.Meta.Should().BeNull("the response attaches no troubleshooter");
    }

    [Test]
    public void DeveloperToolsDisabled_BySafeMode_NamesSafeMode()
    {
        var result = ToolResponse.DeveloperToolsDisabled(DeveloperToolsAvailability.DisabledBySafeMode);

        result.IsError.Should().BeTrue();
        var text = ((TextContentBlock)result.Content!.Single()).Text;
        text.Should().Be("Developer Tools is unavailable while Safe Mode is on, whatever the Developer Tools setting says. The safeMode field of app_get_state names each cause of Safe Mode.");
    }

    [Test]
    public void ResourceNotFound_RendersTheMissingResourceAndStashesTroubleshooterInMeta()
    {
        var result = ToolResponse.ResourceNotFound("Scripts/missing.py");

        result.IsError.Should().BeTrue();
        var text = ((TextContentBlock)result.Content!.Single()).Text;
        text.Should().Be("Resource not found: 'Scripts/missing.py'.");
        result.Meta![ToolResponse.TroubleshooterMetaKey]!.GetValue<string>()
            .Should().Be("troubleshoot_resource_not_found");
    }

    [Test]
    public void HelperTroubleshooters_NamesEveryCategoryHelper()
    {
        // The set of helper-to-troubleshooter pairs is what the guide loader
        // validates against the loaded troubleshooter guides. Pin the contract.
        ToolResponse.HelperTroubleshooters.Keys.Should().BeEquivalentTo(
            "InvalidResourceKey",
            "ResourceNotFound",
            "SpotlightTargetNotFound");
        ToolResponse.HelperTroubleshooters.Values.Should().BeEquivalentTo(
            "troubleshoot_resource_key",
            "troubleshoot_resource_not_found",
            "troubleshoot_spotlight_target");
    }
}
