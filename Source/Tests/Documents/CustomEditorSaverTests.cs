using Celbridge.Documents.Views;
using Celbridge.Host;
using Celbridge.Workspace;
using Microsoft.Extensions.Time.Testing;

namespace Celbridge.Tests.Documents;

/// <summary>
/// Tests for how a custom editor's save asks the page for its content. The page answers each request, so the host
/// learns at once whether the editor saved, is not ready, or failed. Auto-save content waits for the save pass,
/// which writes it between commands.
/// </summary>
[TestFixture]
public class CustomEditorSaverTests
{
    private FakeTimeProvider _timeProvider = null!;
    private FakePage _page = null!;
    private CustomEditorSaver _saver = null!;

    [SetUp]
    public void Setup()
    {
        _timeProvider = new FakeTimeProvider();
        _page = new FakePage();

        var callbacks = new CustomEditorSaveCallbacks(
            _page.RequestSaveAsync,
            _page.WriteContentAsync,
            () => _page.ChangeCount,
            () => _page.HasUnsavedChanges);

        _saver = new CustomEditorSaver(callbacks, _timeProvider);
        _page.Saver = _saver;
    }

    [Test]
    public async Task AnAutoSave_WritesTheContent_OnlyWhenTheSavePassAsks()
    {
        _page.Answer = PageAnswer.Save;

        var saveTask = _saver.SaveAsync(WorkspaceItemSaveReason.AutoSave);

        saveTask.IsCompleted.Should().BeFalse("the content waits for the save pass");
        _page.WrittenContents.Should().BeEmpty();

        await _saver.WriteReceivedContentAsync();
        var result = await saveTask;

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be(WorkspaceItemSaveOutcome.Saved);
        _page.WrittenContents.Should().Equal("content 1");
    }

    [Test]
    public async Task AnEditorThatIsNotReady_SavesNothing()
    {
        _page.Answer = PageAnswer.NotReady;

        var result = await _saver.SaveAsync(WorkspaceItemSaveReason.AutoSave);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be(WorkspaceItemSaveOutcome.NotReady);
        _page.WrittenContents.Should().BeEmpty();
    }

    [Test]
    public async Task AnEditorThatAnswersWithoutSaving_FailsTheSave()
    {
        // An editor that skips the save must say it is not ready. Otherwise the save has failed, and the host reports
        // the failure.
        _page.Answer = PageAnswer.Skip;

        var result = await _saver.SaveAsync(WorkspaceItemSaveReason.AutoSave);

        result.IsFailure.Should().BeTrue();
    }

    [Test]
    public async Task AnEditorWhoseHandlerThrows_FailsTheSave()
    {
        _page.Answer = PageAnswer.Throw;

        var result = await _saver.SaveAsync(WorkspaceItemSaveReason.AutoSave);

        result.IsFailure.Should().BeTrue();
    }

    [Test]
    public async Task AnEditorThatNeverAnswers_FailsTheSave_AfterTheTimeout()
    {
        _page.Answer = PageAnswer.Hang;

        var saveTask = _saver.SaveAsync(WorkspaceItemSaveReason.AutoSave);
        _timeProvider.Advance(CustomEditorSaver.RequestTimeout);

        var result = await saveTask;

        result.IsFailure.Should().BeTrue();
    }

    [Test]
    public async Task ContentWaitingForTheSavePass_IsNotTimedOut()
    {
        // The save pass cannot run while a command runs, for example while the user leaves a dialog open.
        _page.Answer = PageAnswer.Save;

        var saveTask = _saver.SaveAsync(WorkspaceItemSaveReason.AutoSave);
        _timeProvider.Advance(CustomEditorSaver.RequestTimeout);

        await _saver.WriteReceivedContentAsync();
        var result = await saveTask;

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be(WorkspaceItemSaveOutcome.Saved);
    }

    [Test]
    public async Task AReload_DropsTheContentWaitingForTheSavePass()
    {
        // The file replaces the editor's content, so the waiting content is out of date.
        _page.Answer = PageAnswer.Save;
        var saveTask = _saver.SaveAsync(WorkspaceItemSaveReason.AutoSave);

        _saver.DiscardReceivedContent();
        await _saver.WriteReceivedContentAsync();

        (await saveTask).IsSuccess.Should().BeTrue();
        _page.WrittenContents.Should().BeEmpty();
    }

    [Test]
    public async Task AReload_DropsContentThatAnswersARequestSentBeforeIt()
    {
        // The page took the content before reading the file again.
        _page.Answer = PageAnswer.SaveLater;
        var saveTask = _saver.SaveAsync(WorkspaceItemSaveReason.AutoSave);

        _saver.DiscardReceivedContent();
        _page.HandOverContent();
        await _saver.WriteReceivedContentAsync();

        (await saveTask).IsSuccess.Should().BeTrue();
        _page.WrittenContents.Should().BeEmpty();
    }

    [Test]
    public async Task AnAutoSave_WhileARequestIsOutstanding_ReturnsThatRequest()
    {
        _page.Answer = PageAnswer.Save;

        var firstSave = _saver.SaveAsync(WorkspaceItemSaveReason.AutoSave);
        var secondSave = _saver.SaveAsync(WorkspaceItemSaveReason.AutoSave);

        secondSave.Should().BeSameAs(firstSave);
        _page.Reasons.Should().ContainSingle();

        await _saver.WriteReceivedContentAsync();
        await firstSave;
    }

    [Test]
    public async Task ACloseSave_WritesTheContent_WithoutTheSavePass()
    {
        _page.Answer = PageAnswer.Save;

        var result = await _saver.SaveAsync(WorkspaceItemSaveReason.Close);

        result.Value.Should().Be(WorkspaceItemSaveOutcome.Saved);
        _page.Reasons.Should().Equal(SaveRequestReason.Close);
        _page.WrittenContents.Should().Equal("content 1");
    }

    [Test]
    public async Task ACloseSave_WritesContentThatIsWaitingForTheSavePass()
    {
        // The close runs inside a command, so the save pass cannot run until it ends. The close writes the content.
        _page.Answer = PageAnswer.Save;
        var autoSave = _saver.SaveAsync(WorkspaceItemSaveReason.AutoSave);

        var closeResult = await _saver.SaveAsync(WorkspaceItemSaveReason.Close);

        closeResult.Value.Should().Be(WorkspaceItemSaveOutcome.Saved);
        (await autoSave).Value.Should().Be(WorkspaceItemSaveOutcome.Saved);
        _page.WrittenContents.Should().Equal("content 1");
        _page.Reasons.Should().Equal(new[] { SaveRequestReason.AutoSave }, "the document has nothing left to save");
    }

    [Test]
    public async Task ACloseSave_AsksAgain_WhenTheOutstandingRequestWasNotReady()
    {
        _page.Answer = PageAnswer.NotReady;
        var autoSave = _saver.SaveAsync(WorkspaceItemSaveReason.AutoSave);
        await autoSave;

        // The editor finishes the gesture once told the document is closing.
        _page.Answer = PageAnswer.Save;
        var closeResult = await _saver.SaveAsync(WorkspaceItemSaveReason.Close);

        closeResult.Value.Should().Be(WorkspaceItemSaveOutcome.Saved);
        _page.Reasons.Should().Equal(SaveRequestReason.AutoSave, SaveRequestReason.Close);
    }

    [Test]
    public async Task ACloseSave_DoesNotAskAgain_WhenTheOutstandingRequestTimesOut()
    {
        // A page that has stopped answering delays the close by one timeout, not two.
        _page.Answer = PageAnswer.Hang;
        _ = _saver.SaveAsync(WorkspaceItemSaveReason.AutoSave);

        var closeSave = _saver.SaveAsync(WorkspaceItemSaveReason.Close);
        _timeProvider.Advance(CustomEditorSaver.RequestTimeout);

        var closeResult = await closeSave;

        closeResult.IsFailure.Should().BeTrue();
        _page.Reasons.Should().Equal(SaveRequestReason.AutoSave);
    }

    [Test]
    public async Task ACloseSave_HandlesALostAnswer_WhenThePageDisconnectsAfterSaving()
    {
        // The document closes once its content is written. The page may not have answered the save request by then.
        _page.Answer = PageAnswer.SaveThenDisconnect;

        var isExceptionUnobserved = false;
        void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs args)
        {
            if (args.Exception.InnerExceptions.Any(exception => exception.Message == FakePage.DisconnectedMessage))
            {
                isExceptionUnobserved = true;
            }
        }

        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        try
        {
            var result = await _saver.SaveAsync(WorkspaceItemSaveReason.Close);
            _page.Disconnect();

            // The runtime raises UnobservedTaskException when it collects a failed task that nothing awaited.
            GC.Collect();
            GC.WaitForPendingFinalizers();

            result.Value.Should().Be(WorkspaceItemSaveOutcome.Saved);
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
        }

        isExceptionUnobserved.Should().BeFalse();
    }

    [Test]
    public async Task AnAutoSaveAfterAClose_WaitsForTheSavePassAgain()
    {
        // A docked utility stays open after its tab closes.
        _page.Answer = PageAnswer.Save;
        await _saver.SaveAsync(WorkspaceItemSaveReason.Close);

        _page.HasUnsavedChanges = true;
        var autoSave = _saver.SaveAsync(WorkspaceItemSaveReason.AutoSave);

        autoSave.IsCompleted.Should().BeFalse();

        await _saver.WriteReceivedContentAsync();
        await autoSave;
    }

    [Test]
    public async Task ContentSavedWithoutARequest_WaitsForTheSavePass()
    {
        var pageSave = _saver.ReceiveContentAsync("settings");

        pageSave.IsCompleted.Should().BeFalse();

        await _saver.WriteReceivedContentAsync();
        var result = await pageSave;

        result.IsSuccess.Should().BeTrue();
        _page.WrittenContents.Should().Equal("settings");
    }

    [Test]
    public async Task NewerContent_ReplacesContentStillWaiting_AndBothCallersLearnTheResult()
    {
        var firstSave = _saver.ReceiveContentAsync("first");
        var secondSave = _saver.ReceiveContentAsync("second");

        await _saver.WriteReceivedContentAsync();

        (await firstSave).IsSuccess.Should().BeTrue();
        (await secondSave).IsSuccess.Should().BeTrue();
        _page.WrittenContents.Should().Equal("second");
    }

    [Test]
    public async Task ContentSavedWithoutARequest_IncludesTheChangesMadeBeforeItArrived()
    {
        // An edit made while the content waits is missing from the file, so the document must stay unsaved.
        _page.ChangeCount = 4;
        var pageSave = _saver.ReceiveContentAsync("content");

        _page.ChangeCount = 5;
        await _saver.WriteReceivedContentAsync();
        await pageSave;

        _page.WrittenChangeCounts.Should().Equal(4L);
    }

    [Test]
    public async Task ContentAnsweringARequest_IncludesOnlyTheChangesMadeBeforeTheRequest()
    {
        // The page takes its content some time after the request arrives. An edit made in between reaches the host
        // first. The content may be missing that edit, so the document must stay unsaved.
        _page.Answer = PageAnswer.Save;
        _page.ChangeCount = 4;
        _page.EditsBeforeTakingContent = 1;

        var saveTask = _saver.SaveAsync(WorkspaceItemSaveReason.AutoSave);
        await _saver.WriteReceivedContentAsync();
        await saveTask;

        _page.ChangeCount.Should().Be(5);
        _page.WrittenChangeCounts.Should().Equal(4L);
    }

    [Test]
    public async Task AFailedWrite_FailsTheSave()
    {
        _page.Answer = PageAnswer.Save;
        _page.WriteSucceeds = false;

        var saveTask = _saver.SaveAsync(WorkspaceItemSaveReason.AutoSave);
        await _saver.WriteReceivedContentAsync();

        var result = await saveTask;

        result.IsFailure.Should().BeTrue();
    }

    private enum PageAnswer
    {
        Save,
        SaveLater,
        SaveThenDisconnect,
        NotReady,
        Skip,
        Throw,
        Hang
    }

    // Fakes the editor's page and the document's file.
    private sealed class FakePage
    {
        public const string DisconnectedMessage = "The page disconnected";

        private readonly TaskCompletionSource _contentTaken = new();

        private readonly TaskCompletionSource _disconnected = new();

        private int _contentNumber;

        public CustomEditorSaver Saver { get; set; } = null!;

        public PageAnswer Answer { get; set; }

        public bool WriteSucceeds { get; set; } = true;

        public long ChangeCount { get; set; }

        // The edits the user makes after a save request arrives and before the page takes its content, for example
        // during an editor's slow serialization.
        public int EditsBeforeTakingContent { get; set; }

        public bool HasUnsavedChanges { get; set; } = true;

        public List<SaveRequestReason> Reasons { get; } = new();

        public List<string> WrittenContents { get; } = new();

        public List<long> WrittenChangeCounts { get; } = new();

        // The fake onRequestSave handler awaits the save before answering.
        public async Task<RequestSaveResult> RequestSaveAsync(SaveRequestReason reason)
        {
            Reasons.Add(reason);

            switch (Answer)
            {
                case PageAnswer.Save:
                    ChangeCount += EditsBeforeTakingContent;
                    _contentNumber++;
                    await Saver.ReceiveContentAsync($"content {_contentNumber}");
                    return new RequestSaveResult(true);

                case PageAnswer.SaveLater:
                    await _contentTaken.Task;
                    _contentNumber++;
                    await Saver.ReceiveContentAsync($"content {_contentNumber}");
                    return new RequestSaveResult(true);

                case PageAnswer.SaveThenDisconnect:
                    _contentNumber++;
                    await Saver.ReceiveContentAsync($"content {_contentNumber}");
                    await _disconnected.Task;
                    return new RequestSaveResult(true);

                case PageAnswer.NotReady:
                    return new RequestSaveResult(false);

                case PageAnswer.Skip:
                    return new RequestSaveResult(true);

                case PageAnswer.Throw:
                    throw new InvalidOperationException("The page's save handler threw");

                default:
                    await Task.Delay(Timeout.Infinite);
                    return new RequestSaveResult(true);
            }
        }

        // Lets a page answering with SaveLater hand over its content.
        public void HandOverContent()
        {
            _contentTaken.SetResult();
        }

        // Fails the save request sent to a page answering with SaveThenDisconnect.
        public void Disconnect()
        {
            _disconnected.SetException(new InvalidOperationException(DisconnectedMessage));
        }

        public async Task<Result> WriteContentAsync(string content, long changeCount)
        {
            await Task.CompletedTask;

            if (!WriteSucceeds)
            {
                return Result.Fail("The file could not be written");
            }

            WrittenContents.Add(content);
            WrittenChangeCounts.Add(changeCount);
            HasUnsavedChanges = false;

            return Result.Ok();
        }
    }
}
