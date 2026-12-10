using Celbridge.Messaging;
using Celbridge.Resources;
using Celbridge.Workspace;
using Celbridge.WorkspaceUI.Services;

namespace Celbridge.Tests.WorkspaceUI;

/// <summary>
/// Tests for the save pass that runs against every open document and utility.
/// </summary>
[TestFixture]
public class WorkspaceItemSaverTests
{
    private const double TickDelta = 0.016;

    // Longer than the one second wait a first failure schedules, so a tick of this length retries.
    private const double PastFirstRetryDelta = 1.5;

    // Short enough that a stalled write does not slow the suite.
    private const double FlushTimeout = 0.1;

    private IMessengerService _messengerService = null!;
    private WorkspaceItemSaver _workspaceItemSaver = null!;

    private List<int> _pendingSaveCounts = null!;
    private List<IReadOnlyList<ResourceKey>> _retryReports = null!;

    [SetUp]
    public void Setup()
    {
        _messengerService = Substitute.For<IMessengerService>();

        _pendingSaveCounts = new List<int>();
        _retryReports = new List<IReadOnlyList<ResourceKey>>();

        // Capture the messages so a test can read what the tick reported.
        _messengerService
            .When(service => service.Send(Arg.Any<PendingSaveCountMessage>()))
            .Do(call => _pendingSaveCounts.Add(call.Arg<PendingSaveCountMessage>().Count));

        _messengerService
            .When(service => service.Send(Arg.Any<WorkspaceItemSaveRetriesChangedMessage>()))
            .Do(call => _retryReports.Add(call.Arg<WorkspaceItemSaveRetriesChangedMessage>().RetryingResources));

        _workspaceItemSaver = new WorkspaceItemSaver(
            Substitute.For<ILogger<WorkspaceItemSaver>>(),
            _messengerService,
            new SaveRetryTracker());
    }

    [Test]
    public async Task SaveModifiedItems_ReportsAWrittenItemAsNoLongerPending()
    {
        var item = new FakeWorkspaceItem { SaveSucceeds = true };

        var result = await _workspaceItemSaver.SaveModifiedItemsAsync(new[] { item }, TickDelta);

        result.IsSuccess.Should().BeTrue();
        item.SaveCount.Should().Be(1);
        _pendingSaveCounts.Should().Equal(0);
        _retryReports.Should().BeEmpty();
    }

    [Test]
    public async Task SaveModifiedItems_CountsAnItemWaitingForItsTimerAsPending()
    {
        var item = new FakeWorkspaceItem { IsDueToSave = false };

        await _workspaceItemSaver.SaveModifiedItemsAsync(new[] { item }, TickDelta);

        item.SaveCount.Should().Be(0);
        _pendingSaveCounts.Should().Equal(1);
    }

    [Test]
    public async Task SaveModifiedItems_ReportsARetryingItemAsRetryingRatherThanSaving()
    {
        var item = new FakeWorkspaceItem { SaveSucceeds = false };

        var result = await _workspaceItemSaver.SaveModifiedItemsAsync(new[] { item }, TickDelta);

        result.IsFailure.Should().BeTrue();
        _pendingSaveCounts.Should().Equal(
            new[] { 0 },
            "an item that cannot be written is not in the middle of being saved");

        _retryReports.Should().HaveCount(1);
        _retryReports[0].Should().ContainSingle()
            .Which.Should().Be(item.FileResource);
    }

    [Test]
    public async Task SaveModifiedItems_GoesOnReportingAHealthyItemAsSaving_WhileAnotherIsBlocked()
    {
        var healthyItem = new FakeWorkspaceItem
        {
            FileResource = new ResourceKey("healthy.md"),
            IsDueToSave = false
        };

        var blockedItem = new FakeWorkspaceItem
        {
            FileResource = new ResourceKey("blocked.md"),
            SaveSucceeds = false
        };

        var items = new[] { healthyItem, blockedItem };

        await _workspaceItemSaver.SaveModifiedItemsAsync(items, TickDelta);
        await _workspaceItemSaver.SaveModifiedItemsAsync(items, TickDelta);

        _pendingSaveCounts.Should().Equal(
            new[] { 1, 1 },
            "a document that cannot be written must not stop the workspace reporting that another one is saving");

        _retryReports.Should().HaveCount(1);
        _retryReports[0].Should().ContainSingle()
            .Which.Should().Be(blockedItem.FileResource);
    }

    [Test]
    public async Task SaveModifiedItems_ReportsTheRetryingSetOnlyWhenItChanges()
    {
        var item = new FakeWorkspaceItem { SaveSucceeds = false };
        var items = new[] { item };

        var firstResult = await _workspaceItemSaver.SaveModifiedItemsAsync(items, TickDelta);
        var secondResult = await _workspaceItemSaver.SaveModifiedItemsAsync(items, PastFirstRetryDelta);

        firstResult.IsFailure.Should().BeTrue();
        secondResult.IsSuccess.Should().BeTrue("the failure has already been reported");
        item.SaveCount.Should().Be(2, "a failed save is attempted again");
        _retryReports.Should().HaveCount(1);
    }

    [Test]
    public async Task SaveModifiedItems_WaitsBeforeRetryingAFailedSave()
    {
        var item = new FakeWorkspaceItem { SaveSucceeds = false };
        var items = new[] { item };

        await _workspaceItemSaver.SaveModifiedItemsAsync(items, TickDelta);
        await _workspaceItemSaver.SaveModifiedItemsAsync(items, TickDelta);

        item.SaveCount.Should().Be(1, "the item is due on every tick, but the retry wait has not elapsed");
    }

    [Test]
    public async Task SaveModifiedItems_LengthensTheWaitAfterEachFailure()
    {
        var item = new FakeWorkspaceItem { SaveSucceeds = false };
        var items = new[] { item };

        await _workspaceItemSaver.SaveModifiedItemsAsync(items, TickDelta);
        await _workspaceItemSaver.SaveModifiedItemsAsync(items, PastFirstRetryDelta);

        item.SaveCount.Should().Be(2);

        // The second failure doubles the wait to two seconds, so the same tick no longer reaches it.
        await _workspaceItemSaver.SaveModifiedItemsAsync(items, PastFirstRetryDelta);

        item.SaveCount.Should().Be(2);

        await _workspaceItemSaver.SaveModifiedItemsAsync(items, PastFirstRetryDelta);

        item.SaveCount.Should().Be(3);
    }

    [Test]
    public async Task SaveModifiedItems_ClearsTheRetryingSet_WhenASaveSucceeds()
    {
        var item = new FakeWorkspaceItem { SaveSucceeds = false };
        var items = new[] { item };

        await _workspaceItemSaver.SaveModifiedItemsAsync(items, TickDelta);

        item.SaveSucceeds = true;
        await _workspaceItemSaver.SaveModifiedItemsAsync(items, PastFirstRetryDelta);

        item.HasUnsavedChanges = true;
        item.SaveSucceeds = false;
        await _workspaceItemSaver.SaveModifiedItemsAsync(items, TickDelta);

        _retryReports.Select(report => report.Count).Should().Equal(1, 0, 1);
    }

    [Test]
    public async Task SaveModifiedItems_ClearsTheRetryingSet_WhenTheItemIsClosed()
    {
        var item = new FakeWorkspaceItem { SaveSucceeds = false };

        await _workspaceItemSaver.SaveModifiedItemsAsync(new[] { item }, TickDelta);
        await _workspaceItemSaver.SaveModifiedItemsAsync(Array.Empty<IWorkspaceItem>(), TickDelta);
        await _workspaceItemSaver.SaveModifiedItemsAsync(new[] { item }, TickDelta);

        _retryReports.Select(report => report.Count).Should().Equal(1, 0, 1);
    }

    [Test]
    public async Task SaveModifiedItems_ClearsTheRetryingSet_WhenAReloadClearsTheItem()
    {
        var item = new FakeWorkspaceItem { SaveSucceeds = false };
        var items = new[] { item };

        await _workspaceItemSaver.SaveModifiedItemsAsync(items, TickDelta);

        // An external change reloads the buffer, which clears the unsaved changes without a save.
        item.HasUnsavedChanges = false;
        await _workspaceItemSaver.SaveModifiedItemsAsync(items, TickDelta);

        item.HasUnsavedChanges = true;
        await _workspaceItemSaver.SaveModifiedItemsAsync(items, TickDelta);

        item.SaveCount.Should().Be(2, "the retry wait went with the failure");
        _retryReports.Select(report => report.Count).Should().Equal(1, 0, 1);
    }

    [Test]
    public async Task SaveModifiedItems_DoesNotReportANonWritableItem()
    {
        var item = new FakeWorkspaceItem
        {
            SaveSucceeds = false,
            WritableState = WritableState.ReadOnlyAttribute
        };

        var result = await _workspaceItemSaver.SaveModifiedItemsAsync(new[] { item }, TickDelta);

        result.IsSuccess.Should().BeTrue();
        _retryReports.Should().BeEmpty("the editor already shows a read-only file as read-only");
        _pendingSaveCounts.Should().Equal(0);
    }

    [Test]
    public async Task SaveModifiedItems_DoesNotCountABlockedItemAsPending_WhileItWaitsToRetry()
    {
        var item = new FakeWorkspaceItem { SaveSucceeds = false };
        var items = new[] { item };

        await _workspaceItemSaver.SaveModifiedItemsAsync(items, TickDelta);

        // The failure scheduled a wait, and the item is no longer due, so it is neither saving nor retrying.
        item.IsDueToSave = false;
        await _workspaceItemSaver.SaveModifiedItemsAsync(items, TickDelta);

        _pendingSaveCounts.Should().Equal(new[] { 0, 0 }, "a blocked item is reported as failing, not as saving");
    }

    [Test]
    public async Task SaveModifiedItems_BacksOffANonWritableItem()
    {
        var item = new FakeWorkspaceItem
        {
            SaveSucceeds = false,
            WritableState = WritableState.ReadOnlyAttribute
        };
        var items = new[] { item };

        await _workspaceItemSaver.SaveModifiedItemsAsync(items, TickDelta);
        await _workspaceItemSaver.SaveModifiedItemsAsync(items, TickDelta);

        item.SaveCount.Should().Be(1, "a read-only file waits rather than being written on every pass");

        await _workspaceItemSaver.SaveModifiedItemsAsync(items, PastFirstRetryDelta);

        item.SaveCount.Should().Be(2);
    }

    [Test]
    public async Task SaveModifiedItems_WithdrawsTheFailure_WhenTheItemTurnsNonWritable()
    {
        var item = new FakeWorkspaceItem { SaveSucceeds = false };
        var items = new[] { item };

        await _workspaceItemSaver.SaveModifiedItemsAsync(items, TickDelta);

        // The file turns read-only on disk.
        item.WritableState = WritableState.ReadOnlyAttribute;
        await _workspaceItemSaver.SaveModifiedItemsAsync(items, PastFirstRetryDelta);

        _retryReports.Select(report => report.Count).Should().Equal(new[] { 1, 0 },
            "a file that turns read-only ends up reported the same way as one that was read-only all along");
    }

    [Test]
    public async Task SaveModifiedItems_WithdrawsTheFailure_WhenTheItemTurnsNonWritableWhileWaitingToRetry()
    {
        var item = new FakeWorkspaceItem { SaveSucceeds = false };
        var items = new[] { item };

        await _workspaceItemSaver.SaveModifiedItemsAsync(items, TickDelta);

        // The wait from the first failure has not elapsed, so no second attempt is made.
        item.WritableState = WritableState.ReadOnlyAttribute;
        await _workspaceItemSaver.SaveModifiedItemsAsync(items, TickDelta);

        item.SaveCount.Should().Be(1);
        _retryReports.Select(report => report.Count).Should().Equal(
            new[] { 1, 0 },
            "the report follows the item's current writable state, not the state at its last attempt");
    }

    [Test]
    public async Task SaveModifiedItems_ReportsAFailure_WhenTheSaveThrows()
    {
        var item = new FakeWorkspaceItem { SaveThrows = true };
        var items = new[] { item };

        var result = await _workspaceItemSaver.SaveModifiedItemsAsync(items, TickDelta);

        result.IsFailure.Should().BeTrue("an editor that throws is a failed save, not a stopped pass");
        _retryReports.Select(report => report.Count).Should().Equal(1);
    }

    [Test]
    public async Task SaveModifiedItems_RetriesOnTheItemsOwnCadence_WhenItIsNotDueOnEveryPass()
    {
        var item = new FakeWorkspaceItem { SaveSucceeds = false, SaveDelay = 1.0 };
        var items = new[] { item };

        await _workspaceItemSaver.SaveModifiedItemsAsync(items, TickDelta);
        item.SaveCount.Should().Be(1);

        // Half a second on, neither the item's timer nor the wait has expired.
        await _workspaceItemSaver.SaveModifiedItemsAsync(items, 0.5);
        item.SaveCount.Should().Be(1);

        // A second later both have, so the item is written again.
        await _workspaceItemSaver.SaveModifiedItemsAsync(items, 1.0);
        item.SaveCount.Should().Be(2);
    }

    [Test]
    public async Task SaveModifiedItems_ReturnsWithoutWaiting_WhileAnEditorIsStillSaving()
    {
        // The save pass runs between commands, so a pass that waited for an editor would hold up every command.
        var item = new FakeWorkspaceItem
        {
            SaveInProgress = new TaskCompletionSource<Result<WorkspaceItemSaveOutcome>>()
        };

        var pass = _workspaceItemSaver.SaveModifiedItemsAsync(new[] { item }, TickDelta);

        pass.IsCompleted.Should().BeTrue("the pass starts the save and moves on");
        item.SaveCount.Should().Be(1);
        _pendingSaveCounts.Should().Equal(new[] { 1 }, "a save in progress is still pending");

        await pass;
    }

    [Test]
    public async Task SaveModifiedItems_DoesNotAskAgain_WhileASaveIsInProgress()
    {
        var item = new FakeWorkspaceItem
        {
            SaveInProgress = new TaskCompletionSource<Result<WorkspaceItemSaveOutcome>>()
        };
        var items = new[] { item };

        await _workspaceItemSaver.SaveModifiedItemsAsync(items, TickDelta);
        await _workspaceItemSaver.SaveModifiedItemsAsync(items, PastFirstRetryDelta);

        item.SaveCount.Should().Be(1);
    }

    [Test]
    public async Task SaveModifiedItems_ReportsASaveInProgress_WhenItFinishesWithAFailure()
    {
        var saveInProgress = new TaskCompletionSource<Result<WorkspaceItemSaveOutcome>>();
        var item = new FakeWorkspaceItem { SaveInProgress = saveInProgress };
        var items = new[] { item };

        await _workspaceItemSaver.SaveModifiedItemsAsync(items, TickDelta);

        saveInProgress.SetResult(Result<WorkspaceItemSaveOutcome>.Fail("The editor did not answer"));
        var result = await _workspaceItemSaver.SaveModifiedItemsAsync(items, TickDelta);

        result.IsFailure.Should().BeTrue();
        _retryReports.Should().ContainSingle()
            .Which.Should().Equal(item.FileResource);
    }

    [Test]
    public async Task SaveModifiedItems_ForgetsAFailure_WhenASaveInProgressSucceeds()
    {
        var item = new FakeWorkspaceItem { SaveSucceeds = false };
        var items = new[] { item };

        await _workspaceItemSaver.SaveModifiedItemsAsync(items, TickDelta);

        var saveInProgress = new TaskCompletionSource<Result<WorkspaceItemSaveOutcome>>();
        item.SaveInProgress = saveInProgress;
        await _workspaceItemSaver.SaveModifiedItemsAsync(items, PastFirstRetryDelta);

        item.HasUnsavedChanges = false;
        saveInProgress.SetResult(WorkspaceItemSaveOutcome.Saved);
        await _workspaceItemSaver.SaveModifiedItemsAsync(items, TickDelta);

        _retryReports.Select(report => report.Count).Should().Equal(1, 0);
    }

    [Test]
    public async Task SaveModifiedItems_WritesTheContentEditorsHandedOver_OnEveryPass()
    {
        // An editor hands over its content while the pass is not running, so the pass writes the content between
        // commands.
        var idleItem = new FakeWorkspaceItem
        {
            FileResource = new ResourceKey("idle.md"),
            HasUnsavedChanges = false
        };

        var savingItem = new FakeWorkspaceItem
        {
            FileResource = new ResourceKey("saving.md"),
            SaveInProgress = new TaskCompletionSource<Result<WorkspaceItemSaveOutcome>>()
        };

        var items = new[] { idleItem, savingItem };

        await _workspaceItemSaver.SaveModifiedItemsAsync(items, TickDelta);
        await _workspaceItemSaver.SaveModifiedItemsAsync(items, TickDelta);

        idleItem.WriteReceivedContentCount.Should().Be(2);
        savingItem.WriteReceivedContentCount.Should().Be(2);
    }

    [Test]
    public async Task SaveModifiedItems_AsksANotReadyEditorAgain_OnTheItemsOwnCadence()
    {
        var item = new FakeWorkspaceItem { IsNotReady = true, SaveDelay = 1.0 };
        var items = new[] { item };

        await _workspaceItemSaver.SaveModifiedItemsAsync(items, TickDelta);
        await _workspaceItemSaver.SaveModifiedItemsAsync(items, 1.0);
        await _workspaceItemSaver.SaveModifiedItemsAsync(items, 1.0);
        await _workspaceItemSaver.SaveModifiedItemsAsync(items, 1.0);

        item.SaveCount.Should().Be(4, "an editor that is not ready has not failed, so its requests do not back off");
        _retryReports.Should().BeEmpty();
        _pendingSaveCounts.Should().Equal(1, 1, 1, 1);
    }

    [Test]
    public async Task SaveModifiedItems_ReportsAnEditorThatStaysNotReady_AfterTheReportDelay()
    {
        var item = new FakeWorkspaceItem { IsNotReady = true };
        var items = new[] { item };

        await _workspaceItemSaver.SaveModifiedItemsAsync(items, TickDelta);
        var beforeDelayResult = await _workspaceItemSaver.SaveModifiedItemsAsync(
            items,
            SaveConstants.NotReadyReportDelay - 1);

        beforeDelayResult.IsSuccess.Should().BeTrue();
        _retryReports.Should().BeEmpty();

        var afterDelayResult = await _workspaceItemSaver.SaveModifiedItemsAsync(items, PastFirstRetryDelta);

        afterDelayResult.IsFailure.Should().BeTrue();
        _retryReports.Should().ContainSingle()
            .Which.Should().Equal(item.FileResource);
    }

    [Test]
    public async Task SaveModifiedItems_WithdrawsTheNotReadyReport_WhenTheEditorSaves()
    {
        var item = new FakeWorkspaceItem { IsNotReady = true };
        var items = new[] { item };

        await _workspaceItemSaver.SaveModifiedItemsAsync(items, TickDelta);
        await _workspaceItemSaver.SaveModifiedItemsAsync(items, SaveConstants.NotReadyReportDelay);

        item.IsNotReady = false;
        item.SaveSucceeds = true;
        await _workspaceItemSaver.SaveModifiedItemsAsync(items, TickDelta);

        _retryReports.Select(report => report.Count).Should().Equal(1, 0);
    }

    [Test]
    public async Task SaveModifiedItems_SavesAReopenedView_WithoutWaitingForTheClosedViewsSave()
    {
        // The resource closes and opens again in a new view between two passes.
        var closedView = new FakeWorkspaceItem
        {
            SaveInProgress = new TaskCompletionSource<Result<WorkspaceItemSaveOutcome>>()
        };
        await _workspaceItemSaver.SaveModifiedItemsAsync(new[] { closedView }, TickDelta);

        var reopenedView = new FakeWorkspaceItem { SaveSucceeds = true };
        await _workspaceItemSaver.SaveModifiedItemsAsync(new[] { reopenedView }, TickDelta);

        reopenedView.SaveCount.Should().Be(1);
    }

    [Test]
    public async Task SaveModifiedItems_DoesNotReportAReopenedView_ForTheClosedViewsFailedSave()
    {
        var closedViewSave = new TaskCompletionSource<Result<WorkspaceItemSaveOutcome>>();
        var closedView = new FakeWorkspaceItem { SaveInProgress = closedViewSave };
        await _workspaceItemSaver.SaveModifiedItemsAsync(new[] { closedView }, TickDelta);

        closedViewSave.SetResult(Result<WorkspaceItemSaveOutcome>.Fail("The closed view's save failed"));

        var reopenedView = new FakeWorkspaceItem { HasUnsavedChanges = false };
        var result = await _workspaceItemSaver.SaveModifiedItemsAsync(new[] { reopenedView }, TickDelta);

        result.IsSuccess.Should().BeTrue();
        _retryReports.Should().BeEmpty();
    }

    [Test]
    public async Task FlushModifiedItems_SavesWithTheCloseReason()
    {
        var item = new FakeWorkspaceItem { SaveSucceeds = true };

        await _workspaceItemSaver.FlushModifiedItemsAsync(new[] { item }, FlushTimeout);

        item.LastSaveReason.Should().Be(WorkspaceItemSaveReason.Close);
    }

    [Test]
    public async Task FlushModifiedItems_WritesEveryItemHoldingUnsavedChanges()
    {
        var document = new FakeWorkspaceItem { FileResource = new ResourceKey("project:notes.txt"), SaveSucceeds = true };
        var utility = new FakeWorkspaceItem { FileResource = new ResourceKey("project:panel.toml"), SaveSucceeds = true };

        await _workspaceItemSaver.FlushModifiedItemsAsync(new[] { document, utility }, FlushTimeout);

        document.SaveCount.Should().Be(1);
        utility.SaveCount.Should().Be(1, "a utility is written by the same flush as a document");
    }

    [Test]
    public async Task FlushModifiedItems_SkipsAnItemWithNothingUnwritten()
    {
        var item = new FakeWorkspaceItem { HasUnsavedChanges = false, SaveSucceeds = true };

        await _workspaceItemSaver.FlushModifiedItemsAsync(new[] { item }, FlushTimeout);

        item.SaveCount.Should().Be(0);
    }

    [Test]
    public async Task FlushModifiedItems_AbandonsAnItemThatDoesNotWriteInTime()
    {
        var stalledItem = new FakeWorkspaceItem { FileResource = new ResourceKey("project:stalled.txt"), SaveHangs = true };
        var nextItem = new FakeWorkspaceItem { FileResource = new ResourceKey("project:notes.txt"), SaveSucceeds = true };

        await _workspaceItemSaver.FlushModifiedItemsAsync(new[] { stalledItem, nextItem }, FlushTimeout);

        nextItem.SaveCount.Should().Be(1, "one editor that never answers must not hold the workspace open");
    }

    [Test]
    public async Task FlushModifiedItems_ContinuesAfterAnItemThrows()
    {
        var throwingItem = new FakeWorkspaceItem { FileResource = new ResourceKey("project:throws.txt"), SaveThrows = true };
        var nextItem = new FakeWorkspaceItem { FileResource = new ResourceKey("project:notes.txt"), SaveSucceeds = true };

        await _workspaceItemSaver.FlushModifiedItemsAsync(new[] { throwingItem, nextItem }, FlushTimeout);

        nextItem.SaveCount.Should().Be(1);
    }

    [Test]
    public async Task FlushModifiedItems_ContinuesAfterAFailedWrite()
    {
        var failingItem = new FakeWorkspaceItem { FileResource = new ResourceKey("project:locked.txt"), SaveSucceeds = false };
        var nextItem = new FakeWorkspaceItem { FileResource = new ResourceKey("project:notes.txt"), SaveSucceeds = true };

        await _workspaceItemSaver.FlushModifiedItemsAsync(new[] { failingItem, nextItem }, FlushTimeout);

        nextItem.SaveCount.Should().Be(1);
    }

    private sealed class FakeWorkspaceItem : IWorkspaceItem
    {
        private double _saveTimer;

        public ResourceKey FileResource { get; init; } = new ResourceKey("test.md");

        public bool HasUnsavedChanges { get; set; } = true;

        public WritableState WritableState { get; set; } = WritableState.Writable;

        public WorkspaceItemPip? Pip => null;

        // Whether the pass finds the item due to be written. Ignored once SaveDelay is set.
        public bool IsDueToSave { get; set; } = true;

        // The cadence the item comes due on, re-arming after each due pass as a document does. Left at
        // zero, IsDueToSave decides instead.
        public double SaveDelay { get; init; }

        public bool SaveSucceeds { get; set; }

        public bool SaveThrows { get; set; }

        // Makes the editor ask to save later, leaving the file unchanged.
        public bool IsNotReady { get; set; }

        // Whether the write never completes, as an editor that has stopped answering does.
        public bool SaveHangs { get; init; }

        // When set, a save stays in progress until the test completes this source, like an editor still working on
        // its answer.
        public TaskCompletionSource<Result<WorkspaceItemSaveOutcome>>? SaveInProgress { get; set; }

        public int SaveCount { get; private set; }

        public WorkspaceItemSaveReason? LastSaveReason { get; private set; }

        public int WriteReceivedContentCount { get; private set; }

        public Result<bool> UpdateSaveTimer(double deltaTime)
        {
            if (!HasUnsavedChanges)
            {
                return Result<bool>.Fail("The item has no unsaved changes.");
            }

            if (SaveDelay <= 0)
            {
                return IsDueToSave;
            }

            _saveTimer -= deltaTime;
            if (_saveTimer > 0)
            {
                return false;
            }

            _saveTimer = SaveDelay;

            return true;
        }

        public async Task<Result<WorkspaceItemSaveOutcome>> SaveAsync(WorkspaceItemSaveReason reason)
        {
            await Task.CompletedTask;

            SaveCount++;
            LastSaveReason = reason;

            if (SaveInProgress is not null)
            {
                return await SaveInProgress.Task;
            }

            if (SaveHangs)
            {
                await Task.Delay(Timeout.Infinite);
            }

            if (SaveThrows)
            {
                throw new InvalidOperationException("Simulated save exception");
            }

            if (IsNotReady)
            {
                return WorkspaceItemSaveOutcome.NotReady;
            }

            if (!SaveSucceeds)
            {
                return Result.Fail("Simulated save failure");
            }

            HasUnsavedChanges = false;

            return WorkspaceItemSaveOutcome.Saved;
        }

        public async Task WriteReceivedContentAsync()
        {
            await Task.CompletedTask;

            WriteReceivedContentCount++;
        }
    }
}
