using Celbridge.Commands;
using Celbridge.Packages;
using Celbridge.ProjectSettings.ViewModels;
using Celbridge.Projects;
using Celbridge.Projects.Services;
using Celbridge.Resources;
using Celbridge.Tests.FileSystem;
using Celbridge.Workspace;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;

namespace Celbridge.Tests.ProjectSettings;

/// <summary>
/// Covers which package rows in the Packages section show a version beside the package name. Also covers the
/// title and the description of each setting of a contribution, and that the section reads each package's strings
/// once.
/// </summary>
[TestFixture]
public class PackagesSectionViewModelTests
{
    private static readonly string ProjectFolderPath =
        Path.Combine(Path.GetTempPath(), "Celbridge", nameof(PackagesSectionViewModelTests));

    private IServiceProvider? _previousServiceProvider;
    private IPackageService _packageService = null!;
    private ProjectSettingsContext _context = null!;

    [SetUp]
    public void Setup()
    {
        // The section acquires its logger from the global ServiceLocator, and labels its rows through the
        // localizer, so both are registered for the duration of the fixture.
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(typeof(ILogger<>), typeof(Celbridge.Logging.Services.Logger<>));
        services.AddSingleton(Substitute.For<IStringLocalizer>());

        _previousServiceProvider = ServiceLocator.ServiceProvider;
        ServiceLocator.Initialize(services.BuildServiceProvider());

        _packageService = Substitute.For<IPackageService>();
        _packageService.GetContributionIssues().Returns([]);

        var resourceService = Substitute.For<IResourceService>();
        resourceService.RootHandlers.Returns(TestRootHandlers.Create(ProjectFolderPath));

        var workspaceService = Substitute.For<IWorkspaceService>();
        workspaceService.PackageService.Returns(_packageService);
        workspaceService.ResourceService.Returns(resourceService);

        var workspaceWrapper = Substitute.For<IWorkspaceWrapper>();
        workspaceWrapper.HasWorkspaceService.Returns(true);
        workspaceWrapper.WorkspaceService.Returns(workspaceService);

        _context = new ProjectSettingsContext(
            workspaceWrapper,
            Substitute.For<IProjectService>(),
            Substitute.For<ICommandService>(),
            () => { });
        _context.Draft = new ProjectConfigDraft(new ProjectConfig());
    }

    [TearDown]
    public void TearDown()
    {
        if (_previousServiceProvider is not null)
        {
            ServiceLocator.Initialize(_previousServiceProvider);
        }
        else
        {
            ServiceLocator.Reset();
        }
    }

    [Test]
    public void Load_ProjectPackage_ShowsItsPackageVersion()
    {
        var package = CreatePackage("acme-widget", PackageOrigin.Project, new SemanticVersion(2, 1, 0));
        _packageService.GetAllPackages().Returns([package]);

        var viewModel = CreateViewModel();
        viewModel.Load();

        var row = viewModel.Packages.Should().ContainSingle().Subject;
        row.HasVersion.Should().BeTrue();
    }

    [Test]
    public void Load_ProjectPackageAtTheDefaultVersion_ShowsNoVersion()
    {
        // A manifest that sets no version loads at the default, so showing it would tell the user nothing.
        var package = CreatePackage("acme-widget", PackageOrigin.Project, SemanticVersion.Default);
        _packageService.GetAllPackages().Returns([package]);

        var viewModel = CreateViewModel();
        viewModel.Load();

        var row = viewModel.Packages.Should().ContainSingle().Subject;
        row.HasVersion.Should().BeFalse();
        row.VersionText.Should().BeEmpty();
    }

    [Test]
    public void Load_BundledPackage_ShowsNoVersion()
    {
        var package = CreatePackage("celbridge-acme", PackageOrigin.Bundled, new SemanticVersion(2, 1, 0));
        _packageService.GetAllPackages().Returns([package]);

        var viewModel = CreateViewModel();
        viewModel.Load();

        var row = viewModel.Packages.Should().ContainSingle().Subject;
        row.HasVersion.Should().BeFalse();
        row.VersionText.Should().BeEmpty();
    }

    [Test]
    public void Load_ContributionSetting_ShowsItsLocalizedTitleAndDescription()
    {
        var package = CreatePackageWithSetting("AcmeWidget_GridSize_Description");
        _packageService.GetAllPackages().Returns([package]);

        var packageLocalization = Substitute.For<IPackageLocalizationService>();
        packageLocalization.LoadStrings(Arg.Any<PackageInfo>(), Arg.Any<string?>()).Returns(new PackageStrings(
            new Dictionary<string, string>
            {
                ["AcmeWidget_GridSize"] = "Cell Size",
                ["AcmeWidget_GridSize_Description"] = "The size of each grid cell, in pixels."
            }));

        var viewModel = CreateViewModel(packageLocalization);
        viewModel.Load();

        var field = viewModel.Packages.Single().Contributions.Single().ConfigFields.Should().ContainSingle().Subject;
        field.DisplayName.Should().Be("Cell Size");
        field.Description.Should().Be("The size of each grid cell, in pixels.");
    }

    [Test]
    public void Load_ContributionSettingWithoutDescription_ShowsNoDescription()
    {
        var package = CreatePackageWithSetting(string.Empty);
        _packageService.GetAllPackages().Returns([package]);

        var packageLocalization = Substitute.For<IPackageLocalizationService>();
        packageLocalization.LoadStrings(Arg.Any<PackageInfo>(), Arg.Any<string?>()).Returns(PackageStrings.Empty);

        var viewModel = CreateViewModel(packageLocalization);
        viewModel.Load();

        var field = viewModel.Packages.Single().Contributions.Single().ConfigFields.Should().ContainSingle().Subject;
        field.Description.Should().BeEmpty();
    }

    [Test]
    public void Load_PackageWithSeveralContributions_ReadsThePackageStringsOnce()
    {
        var package = CreatePackage("acme-widget", PackageOrigin.Project, SemanticVersion.Default);
        var first = new EditorContribution
        {
            Package = package.Info,
            Id = "widget"
        };
        var second = new EditorContribution
        {
            Package = package.Info,
            Id = "gadget"
        };
        _packageService.GetAllPackages().Returns([package with { Editors = [first, second] }]);

        var packageLocalization = Substitute.For<IPackageLocalizationService>();
        packageLocalization.LoadStrings(Arg.Any<PackageInfo>(), Arg.Any<string?>()).Returns(PackageStrings.Empty);

        var viewModel = CreateViewModel(packageLocalization);
        viewModel.Load();

        viewModel.Packages.Single().Contributions.Should().HaveCount(2);
        packageLocalization.Received(1).LoadStrings(package.Info, Arg.Any<string?>());
    }

    private PackagesSectionViewModel CreateViewModel(IPackageLocalizationService? packageLocalization = null)
    {
        return new PackagesSectionViewModel(_context, packageLocalization ?? Substitute.For<IPackageLocalizationService>());
    }

    private static Package CreatePackageWithSetting(string settingDescription)
    {
        var package = CreatePackage("acme-widget", PackageOrigin.Project, SemanticVersion.Default);

        var setting = new ConfigDescriptor
        {
            Key = "grid-size",
            Type = ConfigValueType.Number,
            DisplayName = "AcmeWidget_GridSize",
            Description = settingDescription
        };

        var contribution = new EditorContribution
        {
            Package = package.Info,
            Id = "widget",
            ConfigDescriptors = [setting]
        };

        return package with { Editors = [contribution] };
    }

    private static Package CreatePackage(string name, PackageOrigin origin, SemanticVersion packageVersion)
    {
        return new Package
        {
            Info = new PackageInfo
            {
                Name = name,
                Origin = origin,
                PackageFolder = Path.Combine(ProjectFolderPath, "packages", name),
                PackageVersion = packageVersion
            }
        };
    }
}
