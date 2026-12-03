using Celbridge.Documents.Helpers;
using Celbridge.Packages;

namespace Celbridge.Tests.Documents;

/// <summary>
/// Covers a package's secrets map: the descriptor's secrets, plus the stored value of each secret the package
/// declares.
/// </summary>
[TestFixture]
public class PackageSecretsTests
{
    private const string PackageName = "acme-agent";

    private IProjectSecretStore _secretStore = null!;

    [SetUp]
    public void Setup()
    {
        _secretStore = Substitute.For<IProjectSecretStore>();
        _secretStore.GetSecrets(PackageName).Returns(new Dictionary<string, string>
        {
            ["api_key"] = "stored-value",
            ["undeclared_key"] = "left-over-value"
        });
    }

    [Test]
    public void Build_DeclaredSecrets_ReadsOnlyThePackagesOwnValues()
    {
        var package = CreatePackage(
            new Dictionary<string, string>
            {
                ["license_key"] = "descriptor-value"
            },
            "api_key",
            "region");

        var secrets = PackageSecrets.Build(package, _secretStore);

        secrets.Should().Equal(new Dictionary<string, string>
        {
            ["license_key"] = "descriptor-value",
            ["api_key"] = "stored-value"
        });
        _secretStore.Received(1).GetSecrets(PackageName);
        _secretStore.DidNotReceive().GetSecrets(Arg.Is<string>(name => name != PackageName));
    }

    [Test]
    public void Build_NoDeclaredSecrets_NeverReadsTheStore()
    {
        var package = CreatePackage(new Dictionary<string, string>());

        var secrets = PackageSecrets.Build(package, _secretStore);

        secrets.Should().BeEmpty();
        _secretStore.DidNotReceiveWithAnyArgs().GetSecrets(default!);
    }

    private static PackageInfo CreatePackage(IReadOnlyDictionary<string, string> descriptorSecrets, params string[] declaredKeys)
    {
        var declarations = declaredKeys
            .Select(key => new SecretDeclaration
            {
                Key = key,
                DisplayName = $"{key}_Name",
                Description = $"{key}_Description"
            })
            .ToList();

        return new PackageInfo
        {
            Name = PackageName,
            Secrets = descriptorSecrets,
            SecretDeclarations = declarations
        };
    }
}
