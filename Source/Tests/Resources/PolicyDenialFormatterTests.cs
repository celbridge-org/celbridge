using Celbridge.Resources;
using Celbridge.Resources.Helpers;
using Celbridge.Tests.Localization;

namespace Celbridge.Tests.Resources;

/// <summary>
/// Tests the reason shown in the dialog for a resource that can't be changed.
/// </summary>
[TestFixture]
public class PolicyDenialFormatterTests
{
    [Test]
    public void TheProjectFile_GetsItsOwnReason()
    {
        var failure = Result.Fail().WithException(new ProjectFileChangeRefusedError());

        var reason = PolicyDenialFormatter.FormatReason(failure, "project.celbridge", TestStringLocalizer.Create());

        reason.Should().Be("The project file can't be moved, renamed or deleted.");
    }

    [Test]
    public void AFailureWithNoTypedError_IsAReadOnlyLocation()
    {
        var failure = Result.Fail("Root 'logs' is read-only.");

        var reason = PolicyDenialFormatter.FormatReason(failure, "run.log", TestStringLocalizer.Create());

        reason.Should().Be("'run.log' is in a read-only location.");
    }
}
