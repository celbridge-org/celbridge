using Celbridge.WebHost;
using Celbridge.WebHost.Platform;

namespace Celbridge.Tests.WebHost;

/// <summary>
/// Unit tests for the snapshot request the macOS web view builds from a page's screenshot clip.
/// </summary>
[TestFixture]
public class MacSnapshotRequestTests
{
    [Test]
    public void ForClip_At100Percent_KeepsTheClip()
    {
        var clip = new ScreenshotClip(10, 20, 600, 400, 1.0);

        var request = MacSnapshotRequest.ForClip(clip, zoomFactor: 1.0, "png", 90);

        request.ClipX.Should().Be(10);
        request.ClipY.Should().Be(20);
        request.ClipWidth.Should().Be(600);
        request.ClipHeight.Should().Be(400);
        request.SnapshotWidth.Should().Be(600);
    }

    [Test]
    public void ForClip_OnAZoomedPage_ScalesTheClipToViewPoints()
    {
        // At 150% a page 648 CSS pixels wide fills a view 972 points wide.
        var clip = new ScreenshotClip(100, 50, 648, 400, 0.5);

        var request = MacSnapshotRequest.ForClip(clip, zoomFactor: 1.5, "png", 90);

        request.ClipX.Should().Be(150);
        request.ClipY.Should().Be(75);
        request.ClipWidth.Should().Be(972);
        request.ClipHeight.Should().Be(600);
        request.SnapshotWidth.Should().Be(324);
    }

    [Test]
    public void ForClip_WithNoClip_CapturesTheWholeView()
    {
        var request = MacSnapshotRequest.ForClip(null, zoomFactor: 1.5, "jpeg", 80);

        request.ClipWidth.Should().Be(0);
        request.ClipHeight.Should().Be(0);
        request.SnapshotWidth.Should().Be(0);
        request.Format.Should().Be("jpeg");
        request.Quality.Should().Be(80);
    }
}
