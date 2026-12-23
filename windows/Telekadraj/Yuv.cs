namespace Telekadraj;

public static unsafe class Yuv
{
    /// <summary>Tightly packed NV12, I420 or RGBA to NV12, rotated clockwise and then optionally mirrored.</summary>
    public static void ToNv12(byte* src, string format, int w, int h, int rotation, bool mirror, byte* dst)
    {
        if (format is "RGBA" or "RGBX")
        {
            var tmp = System.Buffers.ArrayPool<byte>.Shared.Rent(w * h * 3 / 2);
            fixed (byte* t = tmp) { RgbaToNv12(src, w, h, t); ToNv12(t, "NV12", w, h, rotation, mirror, dst); }
            System.Buffers.ArrayPool<byte>.Shared.Return(tmp);
            return;
        }

        int size = w * h, cw = w / 2, ch = h / 2;
        bool nv12 = format == "NV12", plain = rotation == 0 && !mirror;
        if (plain) Buffer.MemoryCopy(src, dst, size, size);
        else Plane(src, 1, w, h, rotation, mirror, dst, 1);

        if (!nv12)
        {
            Plane(src + size, 1, cw, ch, rotation, mirror, dst + size, 2);
            Plane(src + size + cw * ch, 1, cw, ch, rotation, mirror, dst + size + 1, 2);
        }
        else if (plain) Buffer.MemoryCopy(src + size, dst + size, size / 2, size / 2);
        else
        {
            Plane(src + size, 2, cw, ch, rotation, mirror, dst + size, 2);
            Plane(src + size + 1, 2, cw, ch, rotation, mirror, dst + size + 1, 2);
        }
    }

    static void Plane(byte* src, int pixel, int w, int h, int rotation, bool mirror, byte* dst, int dstPixel)
    {
        int stride = w * pixel;
        int dw = rotation is 90 or 270 ? h : w, dh = rotation is 90 or 270 ? w : h;
        const int band = 32;
        Parallel.For(0, (dh + band - 1) / band, b =>
        {
            for (var y = b * band; y < Math.Min(dh, (b + 1) * band); y++)
            {
                var (start, step) = rotation switch
                {
                    90 => ((h - 1) * stride + y * pixel, -stride),
                    180 => ((h - 1 - y) * stride + (w - 1) * pixel, -pixel),
                    270 => ((w - 1 - y) * pixel, stride),
                    _ => (y * stride, pixel),
                };
                if (mirror) { start += step * (dw - 1); step = -step; }
                byte* s = src + start, d = dst + y * dw * dstPixel;
                for (var x = 0; x < dw; x++, s += step, d += dstPixel) *d = *s;
            }
        });
    }

    static void RgbaToNv12(byte* s, int w, int h, byte* d)
    {
        Parallel.For(0, h / 2, r =>
        {
            for (var y = r * 2; y < r * 2 + 2; y++)
                for (var x = 0; x < w; x++)
                {
                    var p = s + (y * w + x) * 4;
                    d[y * w + x] = (byte)((47 * p[0] + 157 * p[1] + 16 * p[2] + 4224) >> 8);
                }
            for (var x = 0; x < w; x += 2)
            {
                var p = s + (r * 2 * w + x) * 4;
                var uv = d + w * h + r * w + x;
                uv[0] = (byte)((-26 * p[0] - 87 * p[1] + 112 * p[2] + 32896) >> 8);
                uv[1] = (byte)((112 * p[0] - 102 * p[1] - 10 * p[2] + 32896) >> 8);
            }
        });
    }
}
