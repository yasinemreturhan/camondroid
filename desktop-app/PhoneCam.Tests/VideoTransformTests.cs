using PhoneCam.Media;

namespace PhoneCam.Tests;

public sealed class VideoTransformTests
{
    [Theory]
    [InlineData(0, false, null)]
    [InlineData(90, true, "transpose=clock")]
    [InlineData(180, false, "hflip,vflip")]
    [InlineData(270, true, "transpose=cclock")]
    public void MapsSupportedRotationToFfmpegFilter(int degrees, bool swapsDimensions, string? filter)
    {
        var transform = new VideoTransform(degrees);

        Assert.Equal(swapsDimensions, transform.SwapsDimensions);
        Assert.Equal(filter, transform.FfmpegFilter);
    }

    [Fact]
    public void RejectsUnsupportedRotation()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new VideoTransform(45));
    }

    [Theory]
    [InlineData(0, "hflip")]
    [InlineData(90, "transpose=clock,hflip")]
    [InlineData(180, "hflip,vflip,hflip")]
    [InlineData(270, "transpose=cclock,hflip")]
    public void AppendsHorizontalMirrorAfterRotation(int degrees, string filter)
    {
        Assert.Equal(filter, new VideoTransform(degrees, mirrorHorizontal: true).FfmpegFilter);
    }
}
