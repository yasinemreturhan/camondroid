using PhoneCam.Media;

namespace PhoneCam.Tests;

public sealed class DecoderRecoveryPolicyTests
{
    private static readonly TimeSpan ActiveWindow = TimeSpan.FromMilliseconds(750);
    private static readonly TimeSpan StallTimeout = TimeSpan.FromMilliseconds(900);
    private static readonly TimeSpan RequestInterval = TimeSpan.FromSeconds(1);

    [Fact]
    public void RequestsKeyFrameWhenInputIsActiveButDecoderIsStalled()
    {
        var policy = new DecoderRecoveryPolicy(ActiveWindow, StallTimeout, RequestInterval);
        var now = System.Diagnostics.Stopwatch.Frequency * 10L;

        Assert.True(policy.ShouldRequestKeyFrame(
            now,
            now - Milliseconds(100),
            now - Milliseconds(1_000),
            now - Milliseconds(2_000),
            decoderSampleDropped: false));
    }

    [Fact]
    public void DoesNotRequestKeyFrameWhenInputHasStopped()
    {
        var policy = new DecoderRecoveryPolicy(ActiveWindow, StallTimeout, RequestInterval);
        var now = System.Diagnostics.Stopwatch.Frequency * 10L;

        Assert.False(policy.ShouldRequestKeyFrame(
            now,
            now - Milliseconds(1_000),
            now - Milliseconds(1_000),
            now - Milliseconds(2_000),
            decoderSampleDropped: false));
    }

    [Fact]
    public void ThrottlesQueueDropRecoveryRequests()
    {
        var policy = new DecoderRecoveryPolicy(ActiveWindow, StallTimeout, RequestInterval);
        var now = System.Diagnostics.Stopwatch.Frequency * 10L;

        Assert.False(policy.ShouldRequestKeyFrame(
            now,
            now,
            now,
            now - Milliseconds(500),
            decoderSampleDropped: true));
    }

    private static long Milliseconds(int value) =>
        (long)(value / 1_000d * System.Diagnostics.Stopwatch.Frequency);
}
