using PhoneCam.Network;

namespace PhoneCam.Tests;

public sealed class SessionMetricsTests
{
    [Fact]
    public void RecordsAndSnapshotsCountersIndependentOfWireFormat()
    {
        var metrics = new SessionMetrics();

        metrics.RecordReceivedFrame();
        metrics.RecordReceivedFrame();
        metrics.RecordDroppedFrame();
        metrics.RecordReconnectAttempt(3);

        var snapshot = metrics.Snapshot();
        Assert.Equal(2, snapshot.ReceivedFrames);
        Assert.Equal(1, snapshot.DroppedFrames);
        Assert.Equal(3, snapshot.ReconnectAttempt);
    }

    [Fact]
    public void ResetClearsFrameCountersButKeepsReconnectAttempt()
    {
        var metrics = new SessionMetrics();
        metrics.RecordReceivedFrame();
        metrics.RecordDroppedFrame();
        metrics.RecordReconnectAttempt(2);

        metrics.Reset();

        var snapshot = metrics.Snapshot();
        Assert.Equal(0, snapshot.ReceivedFrames);
        Assert.Equal(0, snapshot.DroppedFrames);
        Assert.Equal(2, snapshot.ReconnectAttempt);
    }
}
