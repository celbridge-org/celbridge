using Celbridge.FileSystem.Services;
using Microsoft.Extensions.Time.Testing;

namespace Celbridge.Tests.FileSystem;

[TestFixture]
public class FileSystemMonitorTests
{
    private string _tempFolder = null!;

    [SetUp]
    public void Setup()
    {
        _tempFolder = Path.Combine(
            Path.GetTempPath(),
            "Celbridge",
            nameof(FileSystemMonitorTests),
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempFolder);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_tempFolder))
        {
            Directory.Delete(_tempFolder, true);
        }
    }

    private FileSystemMonitor CreateMonitor(string backingFolderPath)
    {
        return CreateMonitor(backingFolderPath, TimeProvider.System);
    }

    private FileSystemMonitor CreateMonitor(string backingFolderPath, TimeProvider timeProvider)
    {
        return new FileSystemMonitor(Substitute.For<ILogger<FileSystemMonitor>>(), backingFolderPath, timeProvider);
    }

    [Test]
    public void Start_Succeeds_OverExistingFolder()
    {
        var monitor = CreateMonitor(_tempFolder);

        monitor.Start().IsSuccess.Should().BeTrue();

        monitor.Dispose();
    }

    [Test]
    public void Start_Fails_WhenBackingFolderMissing()
    {
        var missingFolder = Path.Combine(_tempFolder, "does-not-exist");
        var monitor = CreateMonitor(missingFolder);

        monitor.Start().IsFailure.Should().BeTrue();

        monitor.Dispose();
    }

    [Test]
    public void Dispose_IsIdempotent()
    {
        var monitor = CreateMonitor(_tempFolder);
        monitor.Start().IsSuccess.Should().BeTrue();

        monitor.Dispose();
        Action secondDispose = () => monitor.Dispose();

        secondDispose.Should().NotThrow();
    }

    [Test]
    public void Start_AfterDispose_Fails()
    {
        var monitor = CreateMonitor(_tempFolder);
        monitor.Dispose();

        monitor.Start().IsFailure.Should().BeTrue();
    }

    [Test]
    public async Task Dispose_DuringActiveChangedBurst_DoesNotThrow()
    {
        var monitor = CreateMonitor(_tempFolder);
        monitor.Start().IsSuccess.Should().BeTrue();

        // Churn one file so Changed-debounce timers are repeatedly created and
        // reset while Dispose tears them down, exercising the dispose/timer race
        // and the post-dispose Raise guard.
        var filePath = Path.Combine(_tempFolder, "churn.txt");
        var writer = Task.Run(async () =>
        {
            for (int i = 0; i < 50; i++)
            {
                try
                {
                    await File.WriteAllTextAsync(filePath, i.ToString());
                }
                catch (IOException)
                {
                    // The backing folder may be removed by TearDown timing.
                }
            }
        });

        await Task.Delay(20);

        Action dispose = () => monitor.Dispose();
        dispose.Should().NotThrow();

        await writer;
    }

    [Test]
    public async Task FileSystemChanged_RaisesNoEvents_AfterDispose()
    {
        const int FileCount = 5;
        var lastFileName = $"file{FileCount - 1}.txt";
        var timeProvider = new FakeTimeProvider();
        var monitor = CreateMonitor(_tempFolder, timeProvider);
        var lastFileCreated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var disposed = false;
        var eventsAfterDispose = 0;
        monitor.FileSystemChanged += (_, monitorEvent) =>
        {
            if (Volatile.Read(ref disposed))
            {
                Interlocked.Increment(ref eventsAfterDispose);
            }
            else if (monitorEvent.Kind == FileSystemMonitorEventKind.Created
                && Path.GetFileName(monitorEvent.Path) == lastFileName)
            {
                lastFileCreated.TrySetResult();
            }
        };
        monitor.Start().IsSuccess.Should().BeTrue();

        for (int i = 0; i < FileCount; i++)
        {
            await File.WriteAllTextAsync(Path.Combine(_tempFolder, $"file{i}.txt"), "x");
        }

        // The watcher reports the events in order, and the monitor raises each Created event as soon as it arrives.
        // Once the last file's Created event reaches the handler, no other event is on its way to the handler. The
        // Changed events wait for the fake clock to move.
        await lastFileCreated.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // The flag is set after Dispose returns, so the test counts only the events raised once the monitor is disposed.
        monitor.Dispose();
        Volatile.Write(ref disposed, true);

        // Moving the fake clock past the 75 ms debounce window fires the timer of each Changed event still waiting.
        timeProvider.Advance(TimeSpan.FromSeconds(1));

        eventsAfterDispose.Should().Be(0);
    }
}
