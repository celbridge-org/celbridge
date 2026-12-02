using System.Text;
using Celbridge.FileSystem.Services;
using Celbridge.Settings.Platform;
using Celbridge.Tests.Helpers;

namespace Celbridge.Tests.Settings;

/// <summary>
/// Unit tests for the Windows DPAPI credential store, which keeps each credential in a separate file in a
/// temporary folder. These only run on Windows. The store reports itself unavailable elsewhere.
/// </summary>
[TestFixture]
public class DpapiCredentialStoreTests
{
    private const string TestKey = "Test.Secret";
    private const string TestFileName = "Test.Secret.bin";
    private static readonly byte[] TestSecret = Encoding.UTF8.GetBytes("abc123_supersecretvalue");
    private static readonly byte[] OtherSecret = Encoding.UTF8.GetBytes("other_value");

    private string _credentialsFolder = null!;
    private DpapiCredentialStore _store = null!;

    [SetUp]
    public void Setup()
    {
        _credentialsFolder = Path.Combine(Path.GetTempPath(), "Celbridge", nameof(DpapiCredentialStoreTests), Guid.NewGuid().ToString("N"));
        var fileSystem = new LocalFileSystem(new NullLogger<LocalFileSystem>());
        _store = new DpapiCredentialStore(fileSystem, _credentialsFolder);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_credentialsFolder))
        {
            Directory.Delete(_credentialsFolder, true);
        }
    }

    [Test]
    [Platform("Win")]
    public void IsAvailable_OnWindows_IsTrue()
    {
        _store.IsAvailable.Should().BeTrue();
    }

    [Test]
    [Platform("Win")]
    public void StoreThenRetrieve_RoundTripsSecret()
    {
        _store.StoreCredential(TestKey, TestSecret).IsSuccess.Should().BeTrue();

        var retrieveResult = _store.RetrieveCredential(TestKey);

        retrieveResult.IsSuccess.Should().BeTrue();
        retrieveResult.Value.Should().Equal(TestSecret);
    }

    [Test]
    [Platform("Win")]
    public void Store_WritesCiphertextToAFileNamedAfterTheKey()
    {
        _store.StoreCredential(TestKey, TestSecret);

        var credentialPath = Path.Combine(_credentialsFolder, TestFileName);
        File.Exists(credentialPath).Should().BeTrue();

        var storedText = Encoding.UTF8.GetString(File.ReadAllBytes(credentialPath));
        storedText.Should().NotContain(Encoding.UTF8.GetString(TestSecret));

        Directory.GetFiles(_credentialsFolder).Should().ContainSingle();
    }

    [Test]
    [Platform("Win")]
    public void Retrieve_UnreadableFile_FailsCleanly()
    {
        Directory.CreateDirectory(_credentialsFolder);
        File.WriteAllBytes(Path.Combine(_credentialsFolder, TestFileName), Encoding.UTF8.GetBytes("not ciphertext"));

        var retrieveResult = _store.RetrieveCredential(TestKey);

        retrieveResult.IsFailure.Should().BeTrue();
        retrieveResult.FirstErrorMessage.Should().Contain("could not be read");
    }

    [Test]
    [Platform("Win")]
    public void RetrieveNothingStored_Fails()
    {
        _store.RetrieveCredential(TestKey).IsFailure.Should().BeTrue();
    }

    [Test]
    [Platform("Win")]
    public void ContainsCredential_TracksStoreAndDelete()
    {
        _store.ContainsCredential(TestKey).Should().BeFalse();

        _store.StoreCredential(TestKey, TestSecret);
        _store.ContainsCredential(TestKey).Should().BeTrue();

        _store.DeleteCredential(TestKey).IsSuccess.Should().BeTrue();
        _store.ContainsCredential(TestKey).Should().BeFalse();
    }

    [Test]
    [Platform("Win")]
    public void AddCredential_NothingStored_StoresTheSecret()
    {
        _store.AddCredential(TestKey, TestSecret).IsSuccess.Should().BeTrue();

        _store.RetrieveCredential(TestKey).Value.Should().Equal(TestSecret);
    }

    [Test]
    [Platform("Win")]
    public void AddCredential_CredentialStored_KeepsTheStoredCredential()
    {
        _store.StoreCredential(TestKey, TestSecret);

        _store.AddCredential(TestKey, OtherSecret).IsSuccess.Should().BeTrue();

        _store.RetrieveCredential(TestKey).Value.Should().Equal(TestSecret);
    }

    [Test]
    [Platform("Win")]
    public void AddCredential_CredentialFailsToDecrypt_ReplacesIt()
    {
        Directory.CreateDirectory(_credentialsFolder);
        File.WriteAllBytes(Path.Combine(_credentialsFolder, TestFileName), Encoding.UTF8.GetBytes("not ciphertext"));

        _store.AddCredential(TestKey, TestSecret).IsSuccess.Should().BeTrue();

        _store.RetrieveCredential(TestKey).Value.Should().Equal(TestSecret);
    }

    [Test]
    [Platform("Win")]
    public void StoreCredential_CredentialStored_ReplacesTheCredential()
    {
        _store.StoreCredential(TestKey, TestSecret);

        _store.StoreCredential(TestKey, OtherSecret).IsSuccess.Should().BeTrue();

        _store.RetrieveCredential(TestKey).Value.Should().Equal(OtherSecret);
        Directory.GetFiles(_credentialsFolder).Should().ContainSingle();
    }

    [Test]
    [Platform("Win")]
    public void StoreCredential_KeysThatDifferOnlyByADot_KeepSeparateCredentials()
    {
        _store.StoreCredential("Secrets.EncryptionKey", TestSecret).IsSuccess.Should().BeTrue();
        _store.StoreCredential("SecretsEncryptionKey", OtherSecret).IsSuccess.Should().BeTrue();

        _store.RetrieveCredential("Secrets.EncryptionKey").Value.Should().Equal(TestSecret);
        _store.RetrieveCredential("SecretsEncryptionKey").Value.Should().Equal(OtherSecret);
        Directory.GetFiles(_credentialsFolder).Should().HaveCount(2);
    }

    [Test]
    [Platform("Win")]
    public void StoreCredential_KeyWithAPathCharacter_Fails()
    {
        _store.StoreCredential("Test/Secret", TestSecret).IsFailure.Should().BeTrue();
        _store.StoreCredential(@"..\Secret", TestSecret).IsFailure.Should().BeTrue();

        Directory.Exists(_credentialsFolder).Should().BeFalse();
    }
}
