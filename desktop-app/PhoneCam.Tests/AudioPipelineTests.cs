using PhoneCam.Media;

namespace PhoneCam.Tests;

public sealed class AudioPipelineTests
{
    [Fact]
    public void CalculatesPcm16PeakLevel()
    {
        byte[] pcm = [0x00, 0x00, 0x00, 0x40, 0x00, 0xC0];

        Assert.Equal(50, FfmpegAudioPipeline.CalculatePeakPercent(pcm));
    }

    [Fact]
    public void EmptyPcmHasZeroLevel()
    {
        Assert.Equal(0, FfmpegAudioPipeline.CalculatePeakPercent([]));
    }
}
