using Celbridge.Commands;
using Celbridge.Dialog;
using Celbridge.Messaging;
using Celbridge.Messaging.Services;
using Celbridge.UserInterface;
using Celbridge.UserInterface.Services;
using Celbridge.WebHost;
using Celbridge.Workspace;
using Windows.System;

namespace Celbridge.Tests.UserInterface;

/// <summary>
/// Unit tests for the global keyboard shortcut table. A real MessengerService carries the requests the
/// service broadcasts, so each test asserts on the message a chord produces.
/// </summary>
[TestFixture]
public class KeyboardShortcutServiceTests
{
    private IMessengerService _messengerService = null!;
    private ICommandService _commandService = null!;
    private IWorkspaceWrapper _workspaceWrapper = null!;
    private IDialogService _dialogService = null!;
    private KeyboardShortcutService _shortcutService = null!;
    private object _recipient = null!;

    [SetUp]
    public void Setup()
    {
        _messengerService = new MessengerService();
        _commandService = Substitute.For<ICommandService>();
        _workspaceWrapper = Substitute.For<IWorkspaceWrapper>();
        _workspaceWrapper.IsWorkspaceLoaded.Returns(true);
        _dialogService = Substitute.For<IDialogService>();
        _shortcutService = new KeyboardShortcutService(
            _messengerService,
            _commandService,
            _workspaceWrapper,
            _dialogService);
        _recipient = new object();
    }

    [TearDown]
    public void TearDown()
    {
        _messengerService.UnregisterAll(_recipient);
    }

    [Test]
    public void CommandW_RequestsCloseActiveDocument()
    {
        var closeRequested = false;
        _messengerService.Register<CloseActiveDocumentRequestedMessage>(_recipient, (r, m) => closeRequested = true);

        var handled = _shortcutService.HandleShortcut(VirtualKey.W, control: true, shift: false, alt: false);

        handled.Should().BeTrue();
        closeRequested.Should().BeTrue();
    }

    [Test]
    public void CommandShiftW_RequestsCloseAllDocuments()
    {
        var closeAllRequested = false;
        _messengerService.Register<CloseAllDocumentsRequestedMessage>(_recipient, (r, m) => closeAllRequested = true);

        var handled = _shortcutService.HandleShortcut(VirtualKey.W, control: true, shift: true, alt: false);

        handled.Should().BeTrue();
        closeAllRequested.Should().BeTrue();
    }

    [TestCase(KeyboardShortcutService.OemPlus, false)]
    [TestCase(KeyboardShortcutService.OemPlus, true)]
    [TestCase(VirtualKey.Add, false)]
    [TestCase(KeyboardShortcutService.OemMinus, false)]
    [TestCase(VirtualKey.Subtract, false)]
    [TestCase(VirtualKey.Number0, false)]
    [TestCase(VirtualKey.NumberPad0, false)]
    public void CommandWithAZoomKey_RunsTheDocumentZoomCommand(VirtualKey key, bool shift)
    {
        var handled = _shortcutService.HandleShortcut(key, control: true, shift: shift, alt: false);

        handled.Should().BeTrue();
        _commandService.Received(1).Execute<ISetDocumentZoomCommand>(
            Arg.Any<Action<ISetDocumentZoomCommand>>(),
            Arg.Any<string>(),
            Arg.Any<int>());
    }

    [TestCase("=", DocumentZoomChange.ZoomIn)]
    [TestCase("+", DocumentZoomChange.ZoomIn)]
    [TestCase("-", DocumentZoomChange.ZoomOut)]
    [TestCase("0", DocumentZoomChange.Reset)]
    public void ControlWithAZoomKeyFromAPage_AsksForThatChange(string key, DocumentZoomChange expected)
    {
        var command = Substitute.For<ISetDocumentZoomCommand>();
        _commandService
            .When(service => service.Execute<ISetDocumentZoomCommand>(
                Arg.Any<Action<ISetDocumentZoomCommand>>(),
                Arg.Any<string>(),
                Arg.Any<int>()))
            .Do(call => call.Arg<Action<ISetDocumentZoomCommand>>()(command));

        var handled = _shortcutService.HandleShortcut(key, control: true, shift: false, alt: false);

        handled.Should().BeTrue();
        command.Change.Should().Be(expected);
    }

    [Test]
    public void AZoomKeyWithNoWorkspace_RequestsNothing()
    {
        _workspaceWrapper.IsWorkspaceLoaded.Returns(false);

        var handled = _shortcutService.HandleShortcut(VirtualKey.Number0, control: true, shift: false, alt: false);

        handled.Should().BeFalse();
        _commandService.DidNotReceiveWithAnyArgs().Execute<ISetDocumentZoomCommand>();
    }

    [Test]
    public void AZoomKeyWithADialogOpen_RequestsNothing()
    {
        _dialogService.IsDialogOpen.Returns(true);

        var handled = _shortcutService.HandleShortcut(VirtualKey.Number0, control: true, shift: false, alt: false);

        handled.Should().BeFalse();
        _commandService.DidNotReceiveWithAnyArgs().Execute<ISetDocumentZoomCommand>();
    }

    [Test]
    public void AZoomKeyWithAlt_RequestsNothing()
    {
        var handled = _shortcutService.HandleShortcut(VirtualKey.Number0, control: true, shift: false, alt: true);

        handled.Should().BeFalse();
        _commandService.DidNotReceiveWithAnyArgs().Execute<ISetDocumentZoomCommand>();
    }

    [Test]
    public void UnmodifiedKey_RequestsNothing()
    {
        // Every character typed into a hosted editor reaches the table as a managed key event, so an
        // unmodified key must never match a shortcut.
        var closeRequested = false;
        _messengerService.Register<CloseActiveDocumentRequestedMessage>(_recipient, (r, m) => closeRequested = true);

        var closeHandled = _shortcutService.HandleShortcut(VirtualKey.W, control: false, shift: false, alt: false);

        closeHandled.Should().BeFalse();
        closeRequested.Should().BeFalse();
    }

    [Test]
    public void KeyName_ResolvesToTheSameShortcut()
    {
        // The WebView RPC entry point reports the key by name.
        var closeRequested = false;
        _messengerService.Register<CloseActiveDocumentRequestedMessage>(_recipient, (r, m) => closeRequested = true);

        var handled = _shortcutService.HandleShortcut("w", control: true, shift: false, alt: false);

        handled.Should().BeTrue();
        closeRequested.Should().BeTrue();
    }
}
