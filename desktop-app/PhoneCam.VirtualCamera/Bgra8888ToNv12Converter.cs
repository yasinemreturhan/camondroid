namespace PhoneCam.VirtualCamera;

/// <summary>
/// Converts a tightly-packed BGRA8888 frame (as produced by FfmpegVideoPipeline) into
/// tightly-packed NV12, the only format the native virtual camera media source declares.
/// Pure function: no I/O, no native calls, fully unit-testable.
/// </summary>
public static class Bgra8888ToNv12Converter
{
    public static byte[] Convert(byte[] bgra, int width, int height)
    {
        if (width <= 0 || height <= 0 || width % 2 != 0 || height % 2 != 0)
            throw new ArgumentException("Width and height must be positive and even for 4:2:0 subsampling.");
        if (bgra.Length < width * height * 4)
            throw new ArgumentException("Source buffer is smaller than width*height*4 bytes.");

        var nv12 = new byte[width * height + width * height / 2];
        var ySize = width * height;

        for (var row = 0; row < height; row++)
        {
            var rowOffset = row * width * 4;
            for (var col = 0; col < width; col++)
            {
                var pixelOffset = rowOffset + col * 4;
                byte b = bgra[pixelOffset];
                byte g = bgra[pixelOffset + 1];
                byte r = bgra[pixelOffset + 2];
                nv12[row * width + col] = Luma(r, g, b);
            }
        }

        for (var row = 0; row < height; row += 2)
        {
            var uvRow = row / 2;
            for (var col = 0; col < width; col += 2)
            {
                var pixelOffset = row * width * 4 + col * 4;
                byte b = bgra[pixelOffset];
                byte g = bgra[pixelOffset + 1];
                byte r = bgra[pixelOffset + 2];
                var uvIndex = ySize + uvRow * width + col;
                nv12[uvIndex] = ChromaU(r, g, b);
                nv12[uvIndex + 1] = ChromaV(r, g, b);
            }
        }

        return nv12;
    }

    private static byte Luma(int r, int g, int b) =>
        Clamp(((66 * r + 129 * g + 25 * b + 128) >> 8) + 16);

    private static byte ChromaU(int r, int g, int b) =>
        Clamp(((-38 * r - 74 * g + 112 * b + 128) >> 8) + 128);

    private static byte ChromaV(int r, int g, int b) =>
        Clamp(((112 * r - 94 * g - 18 * b + 128) >> 8) + 128);

    private static byte Clamp(int value) => (byte)Math.Clamp(value, 0, 255);
}
