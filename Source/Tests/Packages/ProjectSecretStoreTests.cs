using System.Text.Json.Nodes;
using Celbridge.FileSystem.Services;
using Celbridge.Messaging;
using Celbridge.Packages;
using Celbridge.Projects;
using Celbridge.Settings;
using Celbridge.Settings.Services;
using Celbridge.Tests.Helpers;
using Celbridge.Tests.Settings;
using Celbridge.Workspace;

namespace Celbridge.Tests.Packages;

/// <summary>
/// Covers the project secret store over a temporary data folder, with the encryption key in an in-memory
/// credential store. To read values back, a test creates a second store, which reads secrets.json from disk.
/// </summary>
[TestFixture]
public class ProjectSecretStoreTests
{
    private const string PackageName = "acme-agent";
    private const string OtherPackageName = "acme-other";
    private const string SecretKey = "api_key";
    private const string OtherSecretKey = "region";
    private const string SecretValue = "sk-test-value-1234";
    private const string OtherSecretValue = "eu-west";
    private const string SecretsFileName = "secrets.json";

    private string _dataFolder = null!;
    private FakeCredentialStore _credentialStore = null!;
    private SettingsService _settingsService = null!;
    private IMessengerService _messengerService = null!;
    private IProjectService _projectService = null!;
    private RecordingLogger<ProjectSecretStore> _logger = null!;

    [SetUp]
    public void Setup()
    {
        _dataFolder = Path.Combine(Path.GetTempPath(), "Celbridge", nameof(ProjectSecretStoreTests), Guid.NewGuid().ToString("N"));

        _credentialStore = new FakeCredentialStore();

        var workspaceWrapper = Substitute.For<IWorkspaceWrapper>();
        workspaceWrapper.IsWorkspaceLoaded.Returns(false);

        _settingsService = new SettingsService(
            new NullLogger<SettingsService>(),
            new FakeSettingsStore(),
            _credentialStore,
            workspaceWrapper);

        _messengerService = Substitute.For<IMessengerService>();

        var project = Substitute.For<IProject>();
        project.ProjectDataFolderPath.Returns(_dataFolder);
        _projectService = Substitute.For<IProjectService>();
        _projectService.CurrentProject.Returns(project);

        _logger = new RecordingLogger<ProjectSecretStore>();
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_dataFolder))
        {
            Directory.Delete(_dataFolder, true);
        }
    }

    [Test]
    public async Task SetValue_ThenGetSecretsAfterAReload_RoundTripsTheValue()
    {
        var setResult = await CreateStore().SetValueAsync(new SecretId(PackageName, SecretKey), SecretValue);
        setResult.IsSuccess.Should().BeTrue();

        var reloadedStore = CreateStore();

        reloadedStore.GetSecrets(PackageName).Should().Equal(new Dictionary<string, string>
        {
            [SecretKey] = SecretValue
        });
        reloadedStore.HasValue(new SecretId(PackageName, SecretKey)).Should().BeTrue();
    }

    [Test]
    public async Task SetValue_WritesCiphertextToSecretsFileAtTheTopOfTheDataFolder()
    {
        await CreateStore().SetValueAsync(new SecretId(PackageName, SecretKey), SecretValue);

        var secretsFilePath = Path.Combine(_dataFolder, SecretsFileName);
        File.Exists(secretsFilePath).Should().BeTrue();
        File.ReadAllText(secretsFilePath).Should().NotContain(SecretValue);
    }

    [Test]
    public async Task GetSecrets_TwoPackagesWithTheSameKey_KeepsTheValuesApart()
    {
        var store = CreateStore();
        await store.SetValueAsync(new SecretId(PackageName, SecretKey), SecretValue);
        await store.SetValueAsync(new SecretId(OtherPackageName, SecretKey), OtherSecretValue);

        var reloadedStore = CreateStore();

        reloadedStore.GetSecrets(PackageName)[SecretKey].Should().Be(SecretValue);
        reloadedStore.GetSecrets(OtherPackageName)[SecretKey].Should().Be(OtherSecretValue);
    }

    [Test]
    public async Task HasValue_NameAndKeyThatJoinTheSameWay_FailsToDecrypt()
    {
        // Package "a/b" with key "c" and package "a" with key "b/c" both join to "a/b/c". The length of the
        // package's name keeps their associated data apart.
        await CreateStore().SetValueAsync(new SecretId("a/b", "c"), SecretValue);

        EditStoredSecret(0, row =>
        {
            row["package"] = "a";
            row["key"] = "b/c";
        });

        CreateStore().HasValue(new SecretId("a", "b/c")).Should().BeFalse();
    }

    [Test]
    public async Task GetSecrets_ValueCopiedToAnotherPackage_FailsToDecrypt()
    {
        await CreateStore().SetValueAsync(new SecretId(PackageName, SecretKey), SecretValue);

        EditStoredSecret(0, row => row["package"] = OtherPackageName);

        var reloadedStore = CreateStore();

        reloadedStore.GetSecrets(OtherPackageName).Should().BeEmpty();
        reloadedStore.HasValue(new SecretId(OtherPackageName, SecretKey)).Should().BeFalse();
    }

    [Test]
    public async Task GetSecrets_ValueFailsToDecrypt_LeavesOnlyThatValueOut()
    {
        var store = CreateStore();
        await store.SetValueAsync(new SecretId(PackageName, SecretKey), SecretValue);
        await store.SetValueAsync(new SecretId(PackageName, OtherSecretKey), OtherSecretValue);

        EditStoredSecret(0, row => row["ciphertext"] = Convert.ToBase64String(new byte[SecretValue.Length]));

        var secrets = CreateStore().GetSecrets(PackageName);

        secrets.Should().Equal(new Dictionary<string, string>
        {
            [OtherSecretKey] = OtherSecretValue
        });
    }

    [Test]
    public async Task GetSecrets_EncryptionKeyMissing_LeavesEveryValueOut()
    {
        await CreateStore().SetValueAsync(new SecretId(PackageName, SecretKey), SecretValue);

        _settingsService.Reset(SettingCatalog.Secrets.EncryptionKey);

        var reloadedStore = CreateStore();

        reloadedStore.GetSecrets(PackageName).Should().BeEmpty();
        reloadedStore.HasValue(new SecretId(PackageName, SecretKey)).Should().BeFalse();
    }

    [Test]
    public async Task RemoveValue_RemovesTheValueAndSendsTheMessage()
    {
        var store = CreateStore();
        await store.SetValueAsync(new SecretId(PackageName, SecretKey), SecretValue);
        _messengerService.ClearReceivedCalls();

        var removeResult = await store.RemoveValueAsync(new SecretId(PackageName, SecretKey));

        removeResult.IsSuccess.Should().BeTrue();
        CreateStore().GetSecrets(PackageName).Should().BeEmpty();
        _messengerService.Received(1).Send(Arg.Is<ProjectSecretsChangedMessage>(message => message.PackageName == PackageName));
    }

    [Test]
    public async Task SetValue_SendsTheMessageWithThePackageName()
    {
        await CreateStore().SetValueAsync(new SecretId(PackageName, SecretKey), SecretValue);

        _messengerService.Received(1).Send(Arg.Is<ProjectSecretsChangedMessage>(message => message.PackageName == PackageName));
    }

    [Test]
    public async Task SecureStoreUnavailable_LeavesTheStoreEmptyAndFailsASave()
    {
        _credentialStore.Available = false;
        var store = CreateStore();

        var setResult = await store.SetValueAsync(new SecretId(PackageName, SecretKey), SecretValue);

        store.IsAvailable.Should().BeFalse();
        setResult.IsFailure.Should().BeTrue();
        store.GetSecrets(PackageName).Should().BeEmpty();
    }

    [Test]
    public async Task NoLogLineOrResultContainsAValue()
    {
        var store = CreateStore();
        await store.SetValueAsync(new SecretId(PackageName, SecretKey), SecretValue);
        EditStoredSecret(0, row => row["tag"] = Convert.ToBase64String(new byte[16]));

        CreateStore().GetSecrets(PackageName);

        _credentialStore.FailStore = true;
        _settingsService.Reset(SettingCatalog.Secrets.EncryptionKey);
        var failedSetResult = await CreateStore().SetValueAsync(new SecretId(PackageName, SecretKey), SecretValue);

        failedSetResult.IsFailure.Should().BeTrue();
        failedSetResult.MessageChain.Should().NotContain(SecretValue);
        _logger.Entries.Should().NotBeEmpty();
        foreach (var entry in _logger.Entries)
        {
            (entry.Message ?? string.Empty).Should().NotContain(SecretValue);
            entry.Arguments.Select(argument => argument?.ToString() ?? string.Empty)
                .Should().NotContain(argument => argument.Contains(SecretValue));
        }
    }

    [Test]
    public async Task GetSecrets_ReadsTheKeyOnceInAProjectLoad()
    {
        await CreateStore().SetValueAsync(new SecretId(PackageName, SecretKey), SecretValue);
        var readCountBefore = _credentialStore.RetrieveCount;

        var reloadedStore = CreateStore();
        reloadedStore.GetSecrets(PackageName);
        reloadedStore.GetSecrets(PackageName);
        reloadedStore.HasValue(new SecretId(PackageName, SecretKey));

        (_credentialStore.RetrieveCount - readCountBefore).Should().Be(1);
    }

    [Test]
    public async Task GetSecrets_PackageWithNoStoredValue_NeverReadsTheKey()
    {
        await CreateStore().SetValueAsync(new SecretId(PackageName, SecretKey), SecretValue);
        var readCountBefore = _credentialStore.RetrieveCount;

        var reloadedStore = CreateStore();
        reloadedStore.GetSecrets(OtherPackageName);
        reloadedStore.HasValue(new SecretId(OtherPackageName, SecretKey));

        _credentialStore.RetrieveCount.Should().Be(readCountBefore);
    }

    [Test]
    public async Task SetValue_FirstSaveCreatesTheKey_GetSecretsReturnsTheValue()
    {
        // A page of the package reads the store before any key exists, and again after the first save.
        var store = CreateStore();
        store.GetSecrets(PackageName).Should().BeEmpty();

        await store.SetValueAsync(new SecretId(PackageName, SecretKey), SecretValue);

        store.GetSecrets(PackageName).Should().Equal(new Dictionary<string, string>
        {
            [SecretKey] = SecretValue
        });
    }

    [Test]
    public async Task SetValue_WriteFails_LeavesTheStoreUnchanged()
    {
        // A folder at the path of secrets.json makes the store's write fail.
        Directory.CreateDirectory(Path.Combine(_dataFolder, SecretsFileName));
        var store = CreateStore();

        var setResult = await store.SetValueAsync(new SecretId(PackageName, SecretKey), SecretValue);

        setResult.IsFailure.Should().BeTrue();
        store.GetSecrets(PackageName).Should().BeEmpty();
        _messengerService.DidNotReceive().Send(Arg.Any<ProjectSecretsChangedMessage>());
    }

    [Test]
    public async Task SetValue_StoredKeyOfTheWrongForm_ReplacesTheKey()
    {
        _settingsService.Set(SettingCatalog.Secrets.EncryptionKey, "not a key");

        var setResult = await CreateStore().SetValueAsync(new SecretId(PackageName, SecretKey), SecretValue);

        setResult.IsSuccess.Should().BeTrue();
        CreateStore().GetSecrets(PackageName)[SecretKey].Should().Be(SecretValue);
    }

    [Test]
    public async Task GetSecrets_KeyReadFails_ReadsTheKeyOnceInAProjectLoad()
    {
        await CreateStore().SetValueAsync(new SecretId(PackageName, SecretKey), SecretValue);
        _credentialStore.FailRetrieve = true;
        var readCountBefore = _credentialStore.RetrieveCount;

        var reloadedStore = CreateStore();
        reloadedStore.GetSecrets(PackageName).Should().BeEmpty();
        reloadedStore.GetSecrets(PackageName);
        reloadedStore.HasValue(new SecretId(PackageName, SecretKey)).Should().BeFalse();

        (_credentialStore.RetrieveCount - readCountBefore).Should().Be(1);
    }

    [Test]
    public async Task GetSecrets_ValueFailsToDecrypt_LogsTheFailureOnce()
    {
        await CreateStore().SetValueAsync(new SecretId(PackageName, SecretKey), SecretValue);
        EditStoredSecret(0, row => row["tag"] = Convert.ToBase64String(new byte[16]));

        var reloadedStore = CreateStore();
        reloadedStore.GetSecrets(PackageName);
        reloadedStore.GetSecrets(PackageName);

        _logger.EntriesAt(LogEntryLevel.Warning).Should().ContainSingle();
    }

    [Test]
    public void GetSecrets_NullRowInTheFile_SkipsTheRow()
    {
        Directory.CreateDirectory(_dataFolder);
        File.WriteAllText(Path.Combine(_dataFolder, SecretsFileName), """{ "secrets": [null] }""");

        CreateStore().GetSecrets(PackageName).Should().BeEmpty();
    }

    private ProjectSecretStore CreateStore()
    {
        return new ProjectSecretStore(
            _logger,
            new LocalFileSystem(new NullLogger<LocalFileSystem>()),
            _settingsService,
            _messengerService,
            _projectService);
    }

    private void EditStoredSecret(int index, Action<JsonObject> edit)
    {
        var secretsFilePath = Path.Combine(_dataFolder, SecretsFileName);
        var root = JsonNode.Parse(File.ReadAllText(secretsFilePath))!.AsObject();
        var row = root["secrets"]![index]!.AsObject();

        edit(row);

        File.WriteAllText(secretsFilePath, root.ToJsonString());
    }
}
