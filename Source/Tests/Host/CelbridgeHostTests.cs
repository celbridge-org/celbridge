using System.Text.Json;
using Celbridge.Host;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Celbridge.Tests.Host;

/// <summary>
/// Tests for CelbridgeHost facade behavior.
/// </summary>
[TestFixture]
public class CelbridgeHostTests
{
    private MockHostChannel _channel = null!;
    private CelbridgeHost _host = null!;
    private IServiceProvider? _previousServiceProvider;

    [SetUp]
    public void SetUp()
    {
        // RpcMessageHandler acquires its logger through the global ServiceLocator, so the locator must
        // be initialized with the Celbridge logger registration before a CelbridgeHost is constructed.
        // The previous provider is captured and restored in TearDown so this fixture leaves the global
        // ServiceLocator exactly as it found it (other fixtures inherit it).
        _previousServiceProvider = ServiceLocator.ServiceProvider;

        var services = new ServiceCollection();
        services.AddLogging();
        services.TryAdd(ServiceDescriptor.Singleton(typeof(ILogger<>), typeof(Celbridge.Logging.Services.Logger<>)));
        ServiceLocator.Initialize(services.BuildServiceProvider());

        _channel = new MockHostChannel();
        _host = new CelbridgeHost(_channel, new StubHostLog());
    }

    // The host registers a log target for every page it hosts, so constructing one needs somewhere for the
    // page's diagnostics to go. These tests do not assert on them.
    private sealed class StubHostLog : IHostLog
    {
        public void OnLog(string? level, string? message)
        {
        }
    }

    [TearDown]
    public void TearDown()
    {
        _host.Dispose();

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
    public void Rpc_IsNotNull_AfterConstruction()
    {
        _host.Rpc.Should().NotBeNull();
    }

    [Test]
    public void Dispose_CanBeCalledMultipleTimes()
    {
        // Act & Assert - should not throw
        _host.Dispose();
        _host.Dispose();
        _host.Dispose();
    }

    [Test]
    public async Task RequestSaveAsync_SendsTheReason_AndReturnsThePagesAnswer()
    {
        _host.StartListening();

        var requestPosted = new TaskCompletionSource();
        _channel.MessagePosted += () => requestPosted.TrySetResult();

        var requestTask = _host.RequestSaveAsync(SaveRequestReason.Close);
        await requestPosted.Task.WaitAsync(TimeSpan.FromSeconds(10));

        _channel.SentMessages.Should().HaveCount(1);
        using var request = JsonDocument.Parse(_channel.SentMessages[0]);
        var root = request.RootElement;
        root.GetProperty("method").GetString().Should().Be("document/requestSave");
        root.GetProperty("params").GetProperty("reason").GetString().Should().Be("close");

        var requestId = root.GetProperty("id").GetInt64();
        _channel.SimulateMessage($$$"""{"jsonrpc":"2.0","id":{{{requestId}}},"result":{"ready":true}}""");

        var answer = await requestTask;

        answer.Ready.Should().BeTrue();
    }

    [Test]
    public async Task NotifyExternalChangeAsync_SendsCorrectMethod()
    {
        // Arrange
        _host.StartListening();

        // Act
        await _host.NotifyExternalChangeAsync(preserveViewState: true);

        // Assert
        _channel.SentMessages.Should().HaveCount(1);
        _channel.SentMessages[0].Should().Contain("document/externalChange");
        _channel.SentMessages[0].Should().Contain("preserveViewState");
    }

    [Test]
    public async Task NotifyRenamedAsync_SendsTheNewNameAndPath()
    {
        _host.StartListening();
        var icon = new DocumentIcon("bs-filetype-html", "#a33b17", "#ec7d58");
        var metadata = new DocumentMetadata(@"C:\Acme\site\renamed.html", "project:site/renamed.html", "renamed.html", "en", "", icon);

        await _host.NotifyRenamedAsync(metadata);

        // The page reads the metadata in the same shape it gets when the document opens.
        _channel.SentMessages.Should().HaveCount(1);
        using var message = JsonDocument.Parse(_channel.SentMessages[0]);
        message.RootElement.GetProperty("method").GetString().Should().Be("document/renamed");

        var sentMetadata = message.RootElement.GetProperty("params").GetProperty("metadata");
        sentMetadata.GetProperty("resourceKey").GetString().Should().Be("project:site/renamed.html");
        sentMetadata.GetProperty("fileName").GetString().Should().Be("renamed.html");

        var sentIcon = sentMetadata.GetProperty("icon");
        sentIcon.GetProperty("name").GetString().Should().Be("bs-filetype-html");
        sentIcon.GetProperty("lightColor").GetString().Should().Be("#a33b17");
        sentIcon.GetProperty("darkColor").GetString().Should().Be("#ec7d58");
    }

    [Test]
    public async Task NotifyRenamedAsync_SendsANullIcon_WhenTheTabShowsTheDefaultIcon()
    {
        _host.StartListening();
        var metadata = new DocumentMetadata(@"C:\Acme\notes.acme", "project:notes.acme", "notes.acme", "en", "", null);

        await _host.NotifyRenamedAsync(metadata);

        // A page tests the icon against null, so the field is sent as null and never left out.
        using var message = JsonDocument.Parse(_channel.SentMessages[0]);
        var sentMetadata = message.RootElement.GetProperty("params").GetProperty("metadata");
        sentMetadata.GetProperty("icon").ValueKind.Should().Be(JsonValueKind.Null);
    }
}
