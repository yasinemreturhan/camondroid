using PhoneCam.VirtualCamera;

namespace PhoneCam.Tests;

public sealed class Bgra8888ToNv12ConverterTests
{
    [Fact]
    public void ConvertsFlatWhiteFrameToExpectedLumaAndNeutralChroma()
    {
        const int width = 4;
        const int height = 2;
        var bgra = new byte[width * height * 4];
        for (var i = 0; i < bgra.Length; i += 4)
        {
            bgra[i] = 255;     // B
            bgra[i + 1] = 255; // G
            bgra[i + 2] = 255; // R
            bgra[i + 3] = 255; // A
        }

        var nv12 = Bgra8888ToNv12Converter.Convert(bgra, width, height);

        Assert.Equal(width * height + width * height / 2, nv12.Length);
        for (var i = 0; i < width * height; i++)
        {
            Assert.Equal(235, nv12[i]); // BT.601 full-white luma clamps to 235
        }
        for (var i = width * height; i < nv12.Length; i++)
        {
            Assert.Equal(128, nv12[i]); // white has zero chroma -> neutral 128
        }
    }

    [Fact]
    public void ConvertsFlatBlackFrameToMinimumLuma()
    {
        const int width = 2;
        const int height = 2;
        var bgra = new byte[width * height * 4];
        for (var i = 3; i < bgra.Length; i += 4)
        {
            bgra[i] = 255; // opaque black
        }

        var nv12 = Bgra8888ToNv12Converter.Convert(bgra, width, height);

        for (var i = 0; i < width * height; i++)
        {
            Assert.Equal(16, nv12[i]); // BT.601 black luma floor
        }
    }

    [Fact]
    public void RejectsOddDimensions()
    {
        var bgra = new byte[3 * 2 * 4];
        Assert.Throws<ArgumentException>(() => Bgra8888ToNv12Converter.Convert(bgra, 3, 2));
    }

    [Fact]
    public void RejectsUndersizedBuffer()
    {
        var bgra = new byte[4 * 4]; // too short for 4x4
        Assert.Throws<ArgumentException>(() => Bgra8888ToNv12Converter.Convert(bgra, 4, 4));
    }
}
