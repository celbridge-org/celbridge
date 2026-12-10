using Celbridge.Documents.Views;
using Celbridge.Host;
using Celbridge.Projects;
using Celbridge.Reports;
using Celbridge.Tests.FileSystem;
using Celbridge.Tests.Helpers;
using Celbridge.Utilities;

namespace Celbridge.Tests.Documents;

/// <summary>
/// Tests for the report half of the editor bridge. A contribution names its own report id, so what
/// the host refuses on the way in is the whole of what stops one report damaging another.
/// </summary>
[TestFixture]
public class CustomDocumentRpcHandlerTests
{
    private const string ConvertReportJson = """
        {
          "version": 1,
          "id": "acme-tiles-convert",
          "title": "Convert Tilesets",
          "generatedAt": "2026-08-18T09:00:00Z",
          "severity": "warning",
          "summary": "1 tileset could not be converted.",
          "sections": [
            {
              "title": "Tilesets",
              "kind": "findings",
              "severity": "warning",
              "items": [
                {
                  "severity": "warning",
                  "message": "Could not be converted.",
                  "resource": "project:tiles/town.tsx",
                  "detail": "unsupported bit depth",
                  "actions": [
                    { "kind": "openResource", "label": "Open", "resource": "project:tiles/town.tsx" }
                  ]
                }
              ]
            }
          ]
        }
        """;

    private string _testFolderPath = null!;
    private string _projectFolderPath = null!;
    private string _dataFolderPath = null!;
    private CustomDocumentRpcHandler _handler = null!;

    [SetUp]
    public void Setup()
    {
        _testFolderPath = Path.Combine(
            Path.GetTempPath(),
            "Celbridge",
            nameof(CustomDocumentRpcHandlerTests),
            Guid.NewGuid().ToString("N"));

        // In the application, the data folder is outside the project folder.
        _projectFolderPath = Path.Combine(_testFolderPath, "Project");
        _dataFolderPath = Path.Combine(_testFolderPath, "Data");
        Directory.CreateDirectory(_projectFolderPath);

        var project = Substitute.For<IProject>();
        project.ProjectFilePath.Returns(Path.Combine(_projectFolderPath, "Project.celbridge"));
        project.ProjectDataFolderPath.Returns(_dataFolderPath);

        var projectService = Substitute.For<IProjectService>();
        projectService.CurrentProject.Returns(project);

        var reportWriter = new ReportWriter(
            TestFileSystem.CreateLocal(),
            Substitute.For<ILogger<ReportWriter>>());

        _handler = new CustomDocumentRpcHandler(
            null!,
            Substitute.For<ILogger<CustomDocumentRpcHandlerTests>>(),
            projectService,
            reportWriter,
            new FakeResourceMonitor(),
            new CustomDocumentCallbacks(
                () => throw new NotSupportedException(),
                content => throw new NotSupportedException(),
                pip => throw new NotSupportedException(),
                (watchId, changes) => throw new NotSupportedException()));
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_testFolderPath))
        {
            try
            {
                Directory.Delete(_testFolderPath, true);
            }
            catch
            {
                // Best effort
            }
        }
    }

    [Test]
    public async Task AWrittenReport_LandsInTheReportsFolderAtItsId()
    {
        var result = await _handler.WriteReportAsync(ConvertReportJson);

        result.Resource.Should().Be("logs:reports/acme-tiles-convert.report");

        var reportPath = Path.Combine(
            ReportLocation.ResolveFolderPath(_dataFolderPath),
            "acme-tiles-convert.report");

        File.Exists(reportPath).Should().BeTrue();
        File.ReadAllText(reportPath).Should().Contain("unsupported bit depth");
    }

    [Test]
    public async Task AReportIdThatEscapesTheFolder_IsRefused()
    {
        // The id becomes a file name and the glob that prunes its history, so it is checked before
        // anything reaches the disk.
        var escapingJson = ConvertReportJson.Replace("acme-tiles-convert", "../../../project-load");

        var act = async () => await _handler.WriteReportAsync(escapingJson);

        await act.Should().ThrowAsync<ArgumentException>();

        Directory.Exists(ReportLocation.ResolveFolderPath(_dataFolderPath))
            .Should().BeFalse();
    }

    [Test]
    public async Task AReportThatIsNotAReport_IsRefused()
    {
        var act = async () => await _handler.WriteReportAsync("{ not json");

        await act.Should().ThrowAsync<ArgumentException>();
    }

    [Test]
    public async Task AnUnknownActionKind_IsRefused()
    {
        // openResource is the only kind, and a report can be shared, so a newer one is not tolerated
        // on the way in even though the editor renders an unknown one harmlessly.
        var unknownActionJson = ConvertReportJson.Replace("openResource", "openUrl");

        var act = async () => await _handler.WriteReportAsync(unknownActionJson);

        await act.Should().ThrowAsync<ArgumentException>();
    }
}
