using System.Threading;

namespace PhoneCam.Network;

/// <summary>
/// Per-session counters kept independent of the wire format so they can back both today's
/// PCP1 telemetry and a future WebRTC stats bridge without changing call sites. Mirrors the
/// Android-side <c>SessionMetrics</c> contract (see docs/transport-evolution.md, phase T1).
/// </summary>
public sealed class SessionMetrics
{
    private long _receivedFrames;
    private long _droppedFrames;
    private int _reconnectAttempt;

    public long RecordReceivedFrame() => Interlocked.Increment(ref _receivedFrames);

    public long RecordDroppedFrame() => Interlocked.Increment(ref _droppedFrames);

    public void RecordReconnectAttempt(int attempt) => Interlocked.Exchange(ref _reconnectAttempt, attempt);

    public void Reset()
    {
        Interlocked.Exchange(ref _receivedFrames, 0);
        Interlocked.Exchange(ref _droppedFrames, 0);
    }

    public SessionMetricsSnapshot Snapshot() => new(
        Interlocked.Read(ref _receivedFrames),
        Interlocked.Read(ref _droppedFrames),
        Volatile.Read(ref _reconnectAttempt));
}

public sealed record SessionMetricsSnapshot(long ReceivedFrames, long DroppedFrames, int ReconnectAttempt);
