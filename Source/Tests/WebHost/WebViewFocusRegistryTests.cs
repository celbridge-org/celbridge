using Celbridge.Automation;
using Celbridge.Messaging;
using Celbridge.Tests.Helpers;
using Celbridge.UserInterface;
using Celbridge.WebHost;
using Celbridge.Workspace;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Celbridge.Tests.WebHost;

/// <summary>
/// Unit tests for the web view focus registry. The views here are fakes, since only the running application can
/// create a WebView2 control, so the tests cover the focus model only. A focus loss the registry accepts waits on
/// the queue of a real control's UI thread. So the loss tests cover only the reports the registry ignores.
/// </summary>
[TestFixture]
public class WebViewFocusRegistryTests
{
    private IServiceProvider? _previousServiceProvider;
    private IFocusService _focusService = null!;
    private IFocusReconciler _focusReconciler = null!;
    private List<FocusClaim> _claims = null!;
    private RecordingLogger<WebViewFocusRegistry> _logger = null!;
    private IAutomationService _automationService = null!;
    private MessageHandler<object, MainWindowDeactivatedMessage>? _onWindowDeactivated;
    private MessageHandler<object, ModalDialogOpenedMessage>? _onModalDialogOpened;
    private MessageHandler<object, ModalDialogClosedMessage>? _onModalDialogClosed;
    private FakeTimeProvider _clock = null!;
    private WebViewFocusRegistry _registry = null!;

    [SetUp]
    public void SetUp()
    {
        // The registry finds the reconciler through the service locator. The previous provider is restored in
        // TearDown, since other fixtures share the locator.
        _previousServiceProvider = ServiceLocator.ServiceProvider;

        _focusReconciler = Substitute.For<IFocusReconciler>();

        var services = new ServiceCollection();
        services.AddSingleton(_focusReconciler);
        ServiceLocator.Initialize(services.BuildServiceProvider());

        _focusService = Substitute.For<IFocusService>();
        _claims = new List<FocusClaim>();
        _focusService
            .When(service => service.OnFocusReceived(Arg.Any<FocusClaim>()))
            .Do(call => _claims.Add(call.Arg<FocusClaim>()));

        var messengerService = Substitute.For<IMessengerService>();
        messengerService
            .When(service => service.Register(Arg.Any<object>(), Arg.Any<MessageHandler<object, MainWindowDeactivatedMessage>>()))
            .Do(call => _onWindowDeactivated = call.Arg<MessageHandler<object, MainWindowDeactivatedMessage>>());
        messengerService
            .When(service => service.Register(Arg.Any<object>(), Arg.Any<MessageHandler<object, ModalDialogOpenedMessage>>()))
            .Do(call => _onModalDialogOpened = call.Arg<MessageHandler<object, ModalDialogOpenedMessage>>());
        messengerService
            .When(service => service.Register(Arg.Any<object>(), Arg.Any<MessageHandler<object, ModalDialogClosedMessage>>()))
            .Do(call => _onModalDialogClosed = call.Arg<MessageHandler<object, ModalDialogClosedMessage>>());

        _logger = new RecordingLogger<WebViewFocusRegistry>();
        _automationService = Substitute.For<IAutomationService>();
        _clock = new FakeTimeProvider();

        _registry = new WebViewFocusRegistry(
            _focusService,
            messengerService,
            _automationService,
            _logger,
            _clock);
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

    private ControlFreeWebView CreateView(string resource)
    {
        var view = new ControlFreeWebView(Substitute.For<IWebViewPlatform>(), new NullLogger<ControlFreeWebView>());
        view.SetResource(new ResourceKey(resource));
        _registry.Register(view, new TestFocusContext(FocusPanelId.Documents).Create());

        return view;
    }

    private ControlFreeWebView CreateViewOutsideAWindow(string resource)
    {
        var view = CreateView(resource);
        view.IsInWindowForTest = false;

        return view;
    }

    // Advances the clock past one of the registry's checks for a view reaching its window.
    private void AdvancePastAWindowCheck()
    {
        _clock.Advance(TimeSpan.FromMilliseconds(20));
    }

    [Test]
    public void FocusFocusedSurface_ForAViewOutsideAWindow_FocusesThePageOnceTheViewArrives()
    {
        var view = CreateViewOutsideAWindow("page.browser");
        _registry.GrantFocus(view);

        _registry.FocusFocusedSurface();

        view.FocusPageCount.Should().Be(1);

        view.IsInWindowForTest = true;
        AdvancePastAWindowCheck();

        view.FocusPageCount.Should().Be(2);
    }

    [Test]
    public void FocusFocusedSurface_ForAViewOutsideAWindow_StopsWaitingWhenTheKeyboardMoves()
    {
        var view = CreateViewOutsideAWindow("page.browser");
        var otherView = new FakeWebView("other.browser");
        _registry.Register(otherView, new TestFocusContext(FocusPanelId.Documents).Create());
        _registry.GrantFocus(view);
        _registry.FocusFocusedSurface();

        _registry.GrantFocus(otherView);
        view.IsInWindowForTest = true;
        AdvancePastAWindowCheck();

        _registry.IsFocusedSurface(otherView).Should().BeTrue();
        view.FocusPageCount.Should().Be(1);
    }

    [Test]
    public void EnteredWindow_FocusedView_TakesTheKeyboardAgain()
    {
        var view = CreateView("notes.md");
        _registry.GrantFocus(view);

        view.RaiseEnteredWindow();

        view.FocusPageCount.Should().Be(1);

        // The keyboard returns to the page as the user left it, so the registry reports no new focus.
        _claims.Should().ContainSingle();
    }

    [Test]
    public void EnteredWindow_ViewWithoutTheKeyboard_LeavesTheKeyboardAlone()
    {
        var focusedView = CreateView("focused.md");
        var otherView = CreateView("other.md");
        _registry.GrantFocus(otherView);
        _registry.GrantFocus(focusedView);

        otherView.RaiseEnteredWindow();

        otherView.FocusPageCount.Should().Be(0);
        focusedView.FocusPageCount.Should().Be(0);
        _registry.IsFocusedSurface(focusedView).Should().BeTrue();
    }

    [Test]
    public void EnteredWindow_AfterAnotherPanelTookTheKeyboard_LeavesTheKeyboardAlone()
    {
        var view = CreateView("notes.md");
        _registry.GrantFocus(view);

        // The focus service runs the release when another panel claims the keyboard.
        _claims[0].ReleaseFocus!.Invoke();
        view.RaiseEnteredWindow();

        view.FocusPageCount.Should().Be(0);
    }

    [Test]
    public void EnteredWindow_WhileAModalDialogIsOpen_LeavesTheKeyboardAlone()
    {
        var view = CreateView("notes.md");
        _registry.GrantFocus(view);
        _onModalDialogOpened!.Invoke(this, new ModalDialogOpenedMessage());

        view.RaiseEnteredWindow();

        view.FocusPageCount.Should().Be(0);
    }

    [Test]
    public void EnteredWindow_ClosedView_DoesNothing()
    {
        var view = CreateView("notes.md");
        _registry.GrantFocus(view);

        view.Dispose();
        view.RaiseEnteredWindow();

        view.FocusPageCount.Should().Be(0);
    }

    [Test]
    public void GrantFocus_RegisteredView_ReportsItsFocusContext()
    {
        var view = new FakeWebView("notes.md");
        var focusContext = new TestFocusContext(FocusPanelId.Documents);
        _registry.Register(view, focusContext.Create());

        _registry.GrantFocus(view);

        _claims.Should().ContainSingle();
        var claim = _claims[0];
        claim.Kind.Should().Be(FocusClaimKind.WebSurface);
        claim.Panel.Should().Be(FocusPanelId.Documents);
        claim.EditTarget.Should().BeSameAs(focusContext.EditTarget);
        claim.Surface!.SurfaceName.Should().Be(view.Resource.ToString());

        _registry.IsFocusedSurface(view).Should().BeTrue();
        _registry.HasFocusedSurface.Should().BeTrue();
        focusContext.FocusGainedCount.Should().Be(1);
        focusContext.DomGrantCount.Should().Be(1);
        _focusReconciler.Received(1).Reconcile();
        _automationService.Received(1).LogEvent(new WebSurfaceFocusedEvent(view.Resource.ToString()));
    }

    [Test]
    public void ReleasingTheClaim_RunsTheViewsReleaseAndClearsItsFocus()
    {
        var view = new FakeWebView("notes.md");
        var focusContext = new TestFocusContext(FocusPanelId.Documents);
        _registry.Register(view, focusContext.Create());
        _registry.GrantFocus(view);

        // The focus service runs the release when another surface or panel claims the keyboard.
        _claims[0].ReleaseFocus!.Invoke();

        focusContext.ReleaseCount.Should().Be(1);
        _registry.IsFocusedSurface(view).Should().BeFalse();
        _registry.HasFocusedSurface.Should().BeFalse();
    }

    [Test]
    public void ClosingView_DropsItsRegistrationAndEditTarget()
    {
        var view = new FakeWebView("notes.md");
        var focusContext = new TestFocusContext(FocusPanelId.Documents);
        _registry.Register(view, focusContext.Create());
        _registry.GrantFocus(view);

        view.Close();

        _registry.IsFocusedSurface(view).Should().BeFalse();
        _registry.HasFocusedSurface.Should().BeFalse();
        _focusService.Received(1).ClearEditTarget(focusContext.EditTarget);

        // A grant to a closed view finds its registration gone, so the claims stay as they were.
        _registry.GrantFocus(view);
        _claims.Should().ContainSingle();
    }

    [Test]
    public void RegisteringAgain_MakesANewSurfaceAndKeepsTheKeyboard()
    {
        var view = new FakeWebView("utils:example.utility");
        var panelFocusContext = new TestFocusContext(FocusPanelId.CustomUtility);
        var documentFocusContext = new TestFocusContext(FocusPanelId.Documents);
        _registry.Register(view, panelFocusContext.Create());
        _registry.GrantFocus(view);

        // A redock registers the live view under the focus context of the area it moved to.
        _registry.Register(view, documentFocusContext.Create());

        _claims.Should().HaveCount(2);
        _claims[1].Panel.Should().Be(FocusPanelId.Documents);
        _claims[1].EditTarget.Should().BeSameAs(documentFocusContext.EditTarget);
        _claims[1].Surface.Should().NotBeSameAs(_claims[0].Surface);
        documentFocusContext.DomGrantCount.Should().Be(1);
        _registry.IsFocusedSurface(view).Should().BeTrue();

        // The registry observes the view once, however many times it registers.
        view.ClosingSubscriberCount.Should().Be(1);
        view.FocusGainedSubscriberCount.Should().Be(1);
    }

    [Test]
    public void FocusGained_RegisteredView_ReportsItsFocus()
    {
        var view = new FakeWebView("notes.md");
        var focusContext = new TestFocusContext(FocusPanelId.Documents);
        _registry.Register(view, focusContext.Create());

        view.RaiseFocusGained();

        _claims.Should().ContainSingle();
        _claims[0].Panel.Should().Be(FocusPanelId.Documents);
        _registry.IsFocusedSurface(view).Should().BeTrue();
        focusContext.FocusGainedCount.Should().Be(1);
        focusContext.DomGrantCount.Should().Be(0);
        _focusReconciler.Received(1).Reconcile();
        _automationService.Received(1).LogEvent(new WebSurfaceFocusedEvent(view.Resource.ToString()));
    }

    [Test]
    public void FocusGained_ViewThatHoldsTheKeyboard_ReportsNothingMore()
    {
        var view = new FakeWebView("notes.md");
        var focusContext = new TestFocusContext(FocusPanelId.Documents);
        _registry.Register(view, focusContext.Create());
        _registry.GrantFocus(view);

        view.RaiseFocusGained();

        _claims.Should().ContainSingle();
        focusContext.FocusGainedCount.Should().Be(1);
        _automationService.Received(1).LogEvent(Arg.Any<WebSurfaceFocusedEvent>());
    }

    [Test]
    public void FocusGained_ClosedView_ReportsNothing()
    {
        var view = new FakeWebView("notes.md");
        _registry.Register(view, new TestFocusContext(FocusPanelId.Documents).Create());

        view.Close();
        view.RaiseFocusGained();

        _claims.Should().BeEmpty();
        view.FocusGainedSubscriberCount.Should().Be(0);
    }

    [Test]
    public void FocusLost_ViewWithoutTheKeyboard_IsIgnored()
    {
        var focusedView = new FakeWebView("focused.md");
        var otherView = new FakeWebView("other.md");
        _registry.Register(focusedView, new TestFocusContext(FocusPanelId.Documents).Create());
        _registry.Register(otherView, new TestFocusContext(FocusPanelId.Documents).Create());
        _registry.GrantFocus(focusedView);

        otherView.RaiseFocusLost();

        ShouldHaveIgnoredFocusLoss("it no longer holds focus");
        _registry.IsFocusedSurface(focusedView).Should().BeTrue();
    }

    [Test]
    public void FocusLost_WhileTheHostWindowIsInactive_IsIgnored()
    {
        var view = new FakeWebView("notes.md");
        _registry.Register(view, new TestFocusContext(FocusPanelId.Documents).Create());
        _registry.GrantFocus(view);
        _onWindowDeactivated!.Invoke(this, new MainWindowDeactivatedMessage());

        view.RaiseFocusLost();

        ShouldHaveIgnoredFocusLoss("the host window is not active");
        _registry.IsFocusedSurface(view).Should().BeTrue();
    }

    [Test]
    public void FocusLost_WhileAModalDialogIsOpen_IsIgnored()
    {
        var view = new FakeWebView("notes.md");
        _registry.Register(view, new TestFocusContext(FocusPanelId.Documents).Create());
        _registry.GrantFocus(view);
        _onModalDialogOpened!.Invoke(this, new ModalDialogOpenedMessage());

        view.RaiseFocusLost();

        ShouldHaveIgnoredFocusLoss("a modal dialog holds the keyboard");
    }

    [Test]
    public void OpeningAModalDialog_TakesTheKeyboardFromTheSurface()
    {
        var view = new FakeWebView("notes.md");
        _registry.Register(view, new TestFocusContext(FocusPanelId.Documents).Create());
        _registry.GrantFocus(view);

        _onModalDialogOpened!.Invoke(this, new ModalDialogOpenedMessage());

        _registry.HasFocusedSurface.Should().BeFalse();
        _registry.IsFocusedSurface(view).Should().BeFalse();
    }

    [Test]
    public void TabKey_WhileAModalDialogIsOpen_StaysOutOfTheSurface()
    {
        var view = new FakeWebView("notes.md");
        var focusContext = new TestFocusContext(FocusPanelId.Documents);
        focusContext.EditTarget.TryHandleTabKey(Arg.Any<bool>()).Returns(true);
        _registry.Register(view, focusContext.Create());
        _registry.GrantFocus(view);
        _onModalDialogOpened!.Invoke(this, new ModalDialogOpenedMessage());

        var handled = _registry.TryHandleTabKey(shift: false, IntPtr.Zero);

        handled.Should().BeFalse();
        focusContext.EditTarget.DidNotReceive().TryHandleTabKey(Arg.Any<bool>());
    }

    [Test]
    public void ClosingAModalDialog_ReturnsTheKeyboardToTheSurface()
    {
        var view = new FakeWebView("notes.md");
        _registry.Register(view, new TestFocusContext(FocusPanelId.Documents).Create());
        _registry.GrantFocus(view);
        _onModalDialogOpened!.Invoke(this, new ModalDialogOpenedMessage());
        view.RaiseFocusLost();

        _onModalDialogClosed!.Invoke(this, new ModalDialogClosedMessage());

        _registry.HasFocusedSurface.Should().BeTrue();
        _registry.IsFocusedSurface(view).Should().BeTrue();
        _focusService.DidNotReceive().ClearFocus();
    }

    private void ShouldHaveIgnoredFocusLoss(string reason)
    {
        _logger.EntriesAt(LogEntryLevel.Debug)
            .Should().ContainSingle(entry => entry.Message!.StartsWith("Ignored a focus loss"))
            .Which.Message.Should().EndWith(reason);
        _focusService.DidNotReceive().ClearFocus();
    }

    [Test]
    public void GrantBeforeRegistration_AppliesWhenTheViewRegisters()
    {
        var view = new FakeWebView("notes.md");
        var focusContext = new TestFocusContext(FocusPanelId.Documents);
        _focusService.FocusedPanel.Returns(FocusPanelId.Documents);

        _registry.GrantFocus(view);
        _claims.Should().BeEmpty();

        _registry.Register(view, focusContext.Create());

        _claims.Should().ContainSingle();
        _registry.IsFocusedSurface(view).Should().BeTrue();
    }

    [Test]
    public void GrantBeforeRegistration_IsDroppedWhenFocusMovedToAnotherPanel()
    {
        var view = new FakeWebView("notes.md");
        var focusContext = new TestFocusContext(FocusPanelId.Documents);
        _focusService.FocusedPanel.Returns(FocusPanelId.Explorer);

        _registry.GrantFocus(view);
        _registry.Register(view, focusContext.Create());

        _claims.Should().BeEmpty();
        _registry.IsFocusedSurface(view).Should().BeFalse();
    }

    [Test]
    public void GrantBeforeRegistration_IsSupersededByALaterGrant()
    {
        var firstView = new FakeWebView("first.md");
        var secondView = new FakeWebView("second.md");
        _focusService.FocusedPanel.Returns(FocusPanelId.Documents);

        _registry.GrantFocus(firstView);
        _registry.GrantFocus(secondView);

        _registry.Register(firstView, new TestFocusContext(FocusPanelId.Documents).Create());
        _claims.Should().BeEmpty();

        _registry.Register(secondView, new TestFocusContext(FocusPanelId.Documents).Create());
        _claims.Should().ContainSingle();
        _registry.IsFocusedSurface(secondView).Should().BeTrue();
    }

    // Counts what the registry does with a focus context's callbacks.
    private sealed class TestFocusContext
    {
        private readonly FocusPanelId _panel;

        public TestFocusContext(FocusPanelId panel)
        {
            _panel = panel;
        }

        public IEditTarget EditTarget { get; } = Substitute.For<IEditTarget>();

        public int ReleaseCount { get; private set; }

        public int DomGrantCount { get; private set; }

        public int FocusGainedCount { get; private set; }

        public WebViewFocusContext Create()
        {
            return new WebViewFocusContext(
                _panel,
                EditTarget,
                ReleaseFocus: () => ReleaseCount++,
                GrantDomFocus: () =>
                {
                    DomGrantCount++;
                    return Task.CompletedTask;
                },
                OnFocusGained: () => FocusGainedCount++);
        }
    }
}
