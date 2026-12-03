using Celbridge.UserInterface;
using Celbridge.UserInterface.ViewModels.Controls;
using Celbridge.UserInterface.Views.Controls;
using Microsoft.Extensions.Localization;

namespace Celbridge.Tests.UserInterface;

/// <summary>
/// Unit tests for the SecretField view model. The field stores its secret in a fake slot. The tests run the
/// view model's commands directly. The field's buttons run the same commands.
/// </summary>
[TestFixture]
public class SecretFieldViewModelTests
{
    private const string TestSecretValue = "abc123_supersecretvalue";

    private FakeSecretSlot _slot = null!;
    private ILogger<SecretFieldViewModel> _logger = null!;
    private SecretFieldViewModel _viewModel = null!;

    [SetUp]
    public void Setup()
    {
        _slot = new FakeSecretSlot();

        var stringLocalizer = Substitute.For<IStringLocalizer>();
        stringLocalizer[Arg.Any<string>()].Returns(
            callInfo => new LocalizedString(callInfo.Arg<string>(), callInfo.Arg<string>()));

        _logger = Substitute.For<ILogger<SecretFieldViewModel>>();
        _viewModel = new SecretFieldViewModel(_logger, stringLocalizer);
    }

    // Opens the entry field and types the given secret into it.
    private void EnterSecret(string secret)
    {
        _viewModel.BeginChangeCommand.Execute(null);
        _viewModel.SecretInput = secret;
    }

    [Test]
    public void Initialize_NothingStored_ShowsSet()
    {
        _viewModel.Initialize(_slot);

        _viewModel.IsSetVisible.Should().BeTrue();
        _viewModel.IsStoredVisible.Should().BeFalse();
    }

    [Test]
    public void Initialize_StoredSecret_ShowsMask()
    {
        _slot.Value = TestSecretValue;

        _viewModel.Initialize(_slot);

        _viewModel.IsStoredVisible.Should().BeTrue();
        _viewModel.IsSetVisible.Should().BeFalse();
        _viewModel.StoredSecretDisplay.Should().Be("********");
    }

    [Test]
    public void Initialize_AnotherSlot_ShowsThatSlotsState()
    {
        _viewModel.Initialize(_slot);
        EnterSecret(TestSecretValue);

        var storedSlot = new FakeSecretSlot { Value = TestSecretValue };
        _viewModel.Initialize(storedSlot);

        _viewModel.IsEditVisible.Should().BeFalse();
        _viewModel.SecretInput.Should().BeEmpty();
        _viewModel.IsStoredVisible.Should().BeTrue();
    }

    [Test]
    public async Task Save_NewSecret_StoresSecretAndShowsMask()
    {
        _viewModel.Initialize(_slot);
        EnterSecret(TestSecretValue);

        await _viewModel.SaveCommand.ExecuteAsync(null);

        _viewModel.IsEditVisible.Should().BeFalse();
        _viewModel.IsStoredVisible.Should().BeTrue();
        _viewModel.IsStatusVisible.Should().BeFalse();
        _viewModel.SecretInput.Should().BeEmpty();
        _slot.Value.Should().Be(TestSecretValue);
    }

    [Test]
    public async Task Save_EntryWithSpaces_StoresTheTrimmedSecret()
    {
        _viewModel.Initialize(_slot);
        EnterSecret($"  {TestSecretValue}  ");

        await _viewModel.SaveCommand.ExecuteAsync(null);

        _slot.Value.Should().Be(TestSecretValue);
    }

    [Test]
    public void Change_Canceled_LeavesStoredSecretUntouched()
    {
        _slot.Value = TestSecretValue;
        _viewModel.Initialize(_slot);
        EnterSecret("a_replacement_secret");

        _viewModel.CancelChangeCommand.Execute(null);

        _viewModel.IsEditVisible.Should().BeFalse();
        _viewModel.IsStoredVisible.Should().BeTrue();
        _slot.Value.Should().Be(TestSecretValue);
    }

    [Test]
    public async Task Change_CanceledAfterFailedSave_ClearsTheError()
    {
        _viewModel.Initialize(_slot);
        EnterSecret(TestSecretValue);
        _slot.FailSet = true;
        await _viewModel.SaveCommand.ExecuteAsync(null);

        _viewModel.CancelChangeCommand.Execute(null);

        _viewModel.IsStatusVisible.Should().BeFalse();
        _viewModel.IsSetVisible.Should().BeTrue();
    }

    [Test]
    public async Task Save_BlankEntry_CannotBeSaved()
    {
        _viewModel.Initialize(_slot);
        EnterSecret("   ");

        _viewModel.IsSaveEnabled.Should().BeFalse();

        await _viewModel.SaveCommand.ExecuteAsync(null);

        _slot.SetCount.Should().Be(0);
    }

    [Test]
    public async Task Save_SlotFails_ShowsErrorAndKeepsTheEntry()
    {
        _viewModel.Initialize(_slot);
        EnterSecret(TestSecretValue);
        _slot.FailSet = true;

        await _viewModel.SaveCommand.ExecuteAsync(null);

        _viewModel.IsStatusVisible.Should().BeTrue();
        _viewModel.StatusSeverity.Should().Be(StatusSeverity.Error);
        _viewModel.StatusMessage.Should().Be("SecretField_SaveFailed");
        _viewModel.IsEditVisible.Should().BeTrue();
        _viewModel.SecretInput.Should().Be(TestSecretValue);
        _slot.Value.Should().BeNull();
    }

    [Test]
    public async Task Save_FieldMovedToAnotherSlotDuringTheSave_LeavesTheNewSlotsState()
    {
        _viewModel.Initialize(_slot);
        EnterSecret(TestSecretValue);
        _slot.PendingSet = new TaskCompletionSource();

        var saveTask = _viewModel.SaveCommand.ExecuteAsync(null);
        var otherSlot = new FakeSecretSlot();
        _viewModel.Initialize(otherSlot);
        _slot.PendingSet.SetResult();
        await saveTask;

        _slot.Value.Should().Be(TestSecretValue);
        _viewModel.IsSetVisible.Should().BeTrue("the new slot holds no value");
        _viewModel.IsStoredVisible.Should().BeFalse();
    }

    [Test]
    public async Task Save_FailsAfterTheFieldMovedToAnotherSlot_LogsTheFailure()
    {
        _viewModel.Initialize(_slot);
        EnterSecret(TestSecretValue);
        _slot.FailSet = true;
        _slot.PendingSet = new TaskCompletionSource();

        var saveTask = _viewModel.SaveCommand.ExecuteAsync(null);
        _viewModel.Initialize(new FakeSecretSlot());
        _slot.PendingSet.SetResult();
        await saveTask;

        _logger.Received(1).LogError(Arg.Any<Result>(), Arg.Any<string?>(), Arg.Any<object?[]>());
        _viewModel.IsStatusVisible.Should().BeFalse("the error belongs to the old slot");
    }

    [Test]
    public async Task Remove_Confirmed_RemovesStoredSecret()
    {
        _slot.Value = TestSecretValue;
        _viewModel.Initialize(_slot);

        _viewModel.BeginRemoveCommand.Execute(null);
        _viewModel.IsRemoveConfirmVisible.Should().BeTrue();

        await _viewModel.ConfirmRemoveCommand.ExecuteAsync(null);

        _viewModel.IsRemoveConfirmVisible.Should().BeFalse();
        _viewModel.IsSetVisible.Should().BeTrue();
        _viewModel.IsStoredVisible.Should().BeFalse();
        _slot.Value.Should().BeNull();
    }

    [Test]
    public async Task Remove_SlotFails_ShowsErrorAndKeepsMask()
    {
        _slot.Value = TestSecretValue;
        _viewModel.Initialize(_slot);
        _slot.FailRemove = true;
        _viewModel.BeginRemoveCommand.Execute(null);

        await _viewModel.ConfirmRemoveCommand.ExecuteAsync(null);

        _viewModel.IsStatusVisible.Should().BeTrue();
        _viewModel.StatusSeverity.Should().Be(StatusSeverity.Error);
        _viewModel.StatusMessage.Should().Be("SecretField_RemoveFailed");
        _viewModel.IsStoredVisible.Should().BeTrue();
        _viewModel.IsSetVisible.Should().BeFalse();
        _slot.Value.Should().Be(TestSecretValue);
    }

    [Test]
    public async Task Remove_FailsAfterTheFieldMovedToAnotherSlot_LogsTheFailure()
    {
        _slot.Value = TestSecretValue;
        _viewModel.Initialize(_slot);
        _slot.FailRemove = true;
        _slot.PendingRemove = new TaskCompletionSource();
        _viewModel.BeginRemoveCommand.Execute(null);

        var removeTask = _viewModel.ConfirmRemoveCommand.ExecuteAsync(null);
        _viewModel.Initialize(new FakeSecretSlot());
        _slot.PendingRemove.SetResult();
        await removeTask;

        _logger.Received(1).LogError(Arg.Any<Result>(), Arg.Any<string?>(), Arg.Any<object?[]>());
        _viewModel.IsStatusVisible.Should().BeFalse("the error belongs to the old slot");
    }

    [Test]
    public void Remove_Canceled_KeepsStoredSecret()
    {
        _slot.Value = TestSecretValue;
        _viewModel.Initialize(_slot);
        _viewModel.BeginRemoveCommand.Execute(null);

        _viewModel.CancelRemoveCommand.Execute(null);

        _viewModel.IsRemoveConfirmVisible.Should().BeFalse();
        _viewModel.IsStoredVisible.Should().BeTrue();
        _slot.Value.Should().Be(TestSecretValue);
    }

    // A slot that keeps its value in memory. Each flag makes the next call fail.
    private sealed class FakeSecretSlot : ISecretSlot
    {
        public string? Value { get; set; }

        public bool FailSet { get; set; }

        public bool FailRemove { get; set; }

        public int SetCount { get; private set; }

        // When set, a save waits for this task before it stores the value.
        public TaskCompletionSource? PendingSet { get; set; }

        // When set, a removal waits for this task before it removes the value.
        public TaskCompletionSource? PendingRemove { get; set; }

        public bool HasValue()
        {
            return Value is not null;
        }

        public async Task<Result> SetValueAsync(string value)
        {
            SetCount++;

            if (PendingSet is not null)
            {
                await PendingSet.Task;
            }

            if (FailSet)
            {
                return Result.Fail("The fake slot failed to store the value");
            }

            Value = value;
            return Result.Ok();
        }

        public async Task<Result> RemoveValueAsync()
        {
            if (PendingRemove is not null)
            {
                await PendingRemove.Task;
            }

            if (FailRemove)
            {
                return Result.Fail("The fake slot failed to remove the value");
            }

            Value = null;
            return Result.Ok();
        }
    }
}
