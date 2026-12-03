using Celbridge.Commands;
using Celbridge.Packages;
using Celbridge.ProjectSettings.ViewModels;
using Celbridge.Projects;
using Celbridge.Projects.Services;
using Celbridge.Tests.Localization;
using Celbridge.Workspace;
using Microsoft.Extensions.DependencyInjection;

namespace Celbridge.Tests.ProjectSettings;

/// <summary>
/// Covers what the Secrets section shows. The section shows a group for each package that declares a secret, an
/// empty message, or a notice for a missing secure store. The tests also check that each field's slot reaches the
/// right secret in the store, and that the section reads each package's strings once.
/// </summary>
[TestFixture]
public class SecretsSectionViewModelTests
{
    private IServiceProvider? _previousServiceProvider;
    private IPackageService _packageService = null!;
    private IProjectSecretStore _secretStore = null!;
    private IPackageLocalizationService _packageLocalization = null!;
    private ProjectSettingsContext _context = null!;

    [SetUp]
    public void Setup()
    {
        // The section gets its labels from ProjectSettingsLabels, which reads the application's strings through the
        // localizer in the ServiceLocator.
        var services = new ServiceCollection();
        services.AddSingleton(TestStringLocalizer.Create());

        _previousServiceProvider = ServiceLocator.ServiceProvider;
        ServiceLocator.Initialize(services.BuildServiceProvider());

        _packageService = Substitute.For<IPackageService>();
        _secretStore = Substitute.For<IProjectSecretStore>();
        _secretStore.IsAvailable.Returns(true);

        _packageLocalization = Substitute.For<IPackageLocalizationService>();
        _packageLocalization.LoadStrings(Arg.Any<PackageInfo>(), Arg.Any<string?>()).Returns(new PackageStrings(
            new Dictionary<string, string>
            {
                ["Acme_Title"] = "Acme Agent",
                ["Acme_ApiKey_Name"] = "API key",
                ["Acme_ApiKey_Description"] = "The key from your Acme account."
            }));

        var workspaceService = Substitute.For<IWorkspaceService>();
        workspaceService.PackageService.Returns(_packageService);
        workspaceService.ProjectSecretStore.Returns(_secretStore);

        var workspaceWrapper = Substitute.For<IWorkspaceWrapper>();
        workspaceWrapper.HasWorkspaceService.Returns(true);
        workspaceWrapper.WorkspaceService.Returns(workspaceService);

        _context = new ProjectSettingsContext(
            workspaceWrapper,
            Substitute.For<IProjectService>(),
            Substitute.For<ICommandService>(),
            () => { });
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
    public void Load_PackageWithSecrets_ShowsAFieldForEachSecret()
    {
        var package = CreatePackage("acme-agent", "Acme_Title",
            CreateDeclaration("api_key", "Acme_ApiKey_Name", "Acme_ApiKey_Description"),
            CreateDeclaration("org_id", "Org ID", ""));
        _packageService.GetAllPackages().Returns([package]);

        var section = CreateSection();
        section.Load();

        section.HasContent.Should().BeTrue();
        var group = section.Groups.Should().ContainSingle().Subject;
        group.Title.Should().Be("Acme Agent Package");
        group.Secrets.Should().HaveCount(2);

        var apiKey = group.Secrets[0];
        apiKey.DisplayName.Should().Be("API key");
        apiKey.Description.Should().Be("The key from your Acme account.");
        apiKey.AutomationId.Should().Be("project-settings-secret:acme-agent:api_key");

        var orgId = group.Secrets[1];
        orgId.DisplayName.Should().Be("Org ID", "a display name with no localization entry shows as written");
        orgId.Description.Should().BeEmpty();
    }

    [Test]
    public void Load_PackageWithoutATitle_TitlesTheGroupFromThePackageName()
    {
        var package = CreatePackage("acme-agent", "", CreateDeclaration("api_key", "Acme_ApiKey_Name", ""));
        _packageService.GetAllPackages().Returns([package]);

        var section = CreateSection();
        section.Load();

        section.Groups.Should().ContainSingle()
            .Which.Title.Should().Be("Acme Agent Package");
    }

    [Test]
    public void Load_SeveralPackages_ReadsEachPackagesStringsOnce()
    {
        var first = CreatePackage("acme-agent", "Acme_Title",
            CreateDeclaration("api_key", "Acme_ApiKey_Name", "Acme_ApiKey_Description"),
            CreateDeclaration("org_id", "Org ID", ""));
        var second = CreatePackage("acme-search", "", CreateDeclaration("search_key", "Search Key", ""));
        _packageService.GetAllPackages().Returns([first, second]);

        var section = CreateSection();
        section.Load();

        _packageLocalization.Received(1).LoadStrings(first.Info, Arg.Any<string?>());
        _packageLocalization.Received(1).LoadStrings(second.Info, Arg.Any<string?>());
    }

    [Test]
    public void Load_PackageWithoutSecrets_HasNoGroup()
    {
        var withSecrets = CreatePackage("acme-agent", "Acme_Title", CreateDeclaration("api_key", "Acme_ApiKey_Name", ""));
        var withoutSecrets = CreatePackage("acme-widget", "");
        _packageService.GetAllPackages().Returns([withoutSecrets, withSecrets]);

        var section = CreateSection();
        section.Load();

        section.Groups.Should().ContainSingle()
            .Which.Secrets.Should().ContainSingle()
            .Which.AutomationId.Should().Be("project-settings-secret:acme-agent:api_key");
    }

    [Test]
    public void Load_NoPackageDeclaresASecret_ShowsTheEmptyMessage()
    {
        _packageService.GetAllPackages().Returns([CreatePackage("acme-widget", "")]);

        var section = CreateSection();
        section.Load();

        section.Groups.Should().BeEmpty();
        section.IsEmpty.Should().BeTrue();
        section.EmptyText.Should().Be("No packages in this project need secrets.");
        section.IsStoreNoticeVisible.Should().BeFalse();
    }

    [Test]
    public void Load_StoreUnavailable_ShowsTheNoticeInPlaceOfTheGroups()
    {
        _secretStore.IsAvailable.Returns(false);
        var package = CreatePackage("acme-agent", "Acme_Title", CreateDeclaration("api_key", "Acme_ApiKey_Name", ""));
        _packageService.GetAllPackages().Returns([package]);

        var section = CreateSection();
        section.Load();

        section.IsStoreNoticeVisible.Should().BeTrue();
        section.StoreNoticeText.Should().Be("Secure storage is not available, so secrets can't be entered.");
        section.Groups.Should().BeEmpty();
        section.HasContent.Should().BeFalse();
        section.IsEmpty.Should().BeFalse();
    }

    [Test]
    public void Load_StoreUnavailableAndNoPackageDeclaresASecret_ShowsTheEmptyMessage()
    {
        _secretStore.IsAvailable.Returns(false);
        _packageService.GetAllPackages().Returns([CreatePackage("acme-widget", "")]);

        var section = CreateSection();
        section.Load();

        section.IsStoreNoticeVisible.Should().BeFalse();
        section.IsEmpty.Should().BeTrue();
    }

    [Test]
    public void Load_AfterTheStoreBecomesAvailable_ClearsTheNotice()
    {
        var package = CreatePackage("acme-agent", "Acme_Title", CreateDeclaration("api_key", "Acme_ApiKey_Name", ""));
        _packageService.GetAllPackages().Returns([package]);
        _secretStore.IsAvailable.Returns(false);
        var section = CreateSection();
        section.Load();

        _secretStore.IsAvailable.Returns(true);
        section.Load();

        section.IsStoreNoticeVisible.Should().BeFalse();
        section.HasContent.Should().BeTrue();
    }

    [Test]
    public async Task Slot_ReachesTheDeclaredSecretInTheStore()
    {
        var package = CreatePackage("acme-agent", "Acme_Title", CreateDeclaration("api_key", "Acme_ApiKey_Name", ""));
        _packageService.GetAllPackages().Returns([package]);
        var secretId = new SecretId("acme-agent", "api_key");
        _secretStore.HasValue(secretId).Returns(true);
        _secretStore.SetValueAsync(secretId, "value").Returns(Result.Ok());
        _secretStore.RemoveValueAsync(secretId).Returns(Result.Ok());

        var section = CreateSection();
        section.Load();
        var slot = section.Groups[0].Secrets[0].Slot;

        slot.HasValue().Should().BeTrue();
        (await slot.SetValueAsync("value")).IsSuccess.Should().BeTrue();
        (await slot.RemoveValueAsync()).IsSuccess.Should().BeTrue();

        await _secretStore.Received(1).SetValueAsync(secretId, "value");
        await _secretStore.Received(1).RemoveValueAsync(secretId);
    }

    [Test]
    public void Load_NoWorkspace_ShowsNeitherTheGroupsNorTheEmptyMessage()
    {
        var context = new ProjectSettingsContext(
            Substitute.For<IWorkspaceWrapper>(),
            Substitute.For<IProjectService>(),
            Substitute.For<ICommandService>(),
            () => { });

        var section = new SecretsSectionViewModel(context, _packageLocalization);
        section.Load();

        section.ContentState.Should().Be(SectionContentState.NotLoaded);
        section.IsStoreNoticeVisible.Should().BeFalse();
    }

    private SecretsSectionViewModel CreateSection()
    {
        return new SecretsSectionViewModel(_context, _packageLocalization);
    }

    private static SecretDeclaration CreateDeclaration(string key, string displayName, string description)
    {
        return new SecretDeclaration
        {
            Key = key,
            DisplayName = displayName,
            Description = description
        };
    }

    private static Package CreatePackage(string name, string title, params SecretDeclaration[] declarations)
    {
        return new Package
        {
            Info = new PackageInfo
            {
                Name = name,
                Title = title,
                Origin = PackageOrigin.Project,
                SecretDeclarations = declarations
            }
        };
    }
}
