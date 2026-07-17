using System.Diagnostics;

namespace PhoneCam.Media;

/// <summary>Detects an active H.264 input whose decoder output has stalled and throttles recovery requests.</summary>
public sealed class DecoderRecoveryPolicy
{
    private readonly long _activeInputWindowTicks;
    private readonly long _decodedFrameTimeoutTicks;
    private readonly long _minimumRequestIntervalTicks;

    public DecoderRecoveryPolicy(
        TimeSpan? activeInputWindow = null,
        TimeSpan? decodedFrameTimeout = null,
        TimeSpan? minimumRequestInterval = null)
    {
        _activeInputWindowTicks = ToStopwatchTicks(activeInputWindow ?? TimeSpan.FromMilliseconds(750));
        _decodedFrameTimeoutTicks = ToStopwatchTicks(decodedFrameTimeout ?? TimeSpan.FromMilliseconds(900));
        _minimumRequestIntervalTicks = ToStopwatchTicks(minimumRequestInterval ?? TimeSpan.FromSeconds(1));
    }

    public bool ShouldRequestKeyFrame(
        long nowTicks,
        long lastInputTicks,
        long lastDecodedTicks,
        long lastRequestTicks,
        bool decoderSampleDropped)
    {
        if (nowTicks - lastRequestTicks < _minimumRequestIntervalTicks) return false;
        if (decoderSampleDropped) return true;

        var inputIsActive = nowTicks - lastInputTicks <= _activeInputWindowTicks;
        var decoderIsStalled = nowTicks - lastDecodedTicks >= _decodedFrameTimeoutTicks;
        return inputIsActive && decoderIsStalled;
    }

    private static long ToStopwatchTicks(TimeSpan value) =>
        checked((long)(value.TotalSeconds * Stopwatch.Frequency));
}
