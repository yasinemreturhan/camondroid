using System.Diagnostics;
using System.IO.MemoryMappedFiles;

namespace Telekadraj;

/// <summary>Publishes decoded frames to OBS and the virtual camera. Layout: native/telekadraj_shm.h.</summary>
public sealed unsafe class FrameHub : IDisposable
{
    public const int Buffers = 3, FrameBytes = 1920 * 1088 * 3 / 2, AudioSamples = 48000, HeaderBytes = 4096;
    const uint Magic = 0x31434350;

    readonly MemoryMappedFile _file;
    readonly MemoryMappedViewAccessor _view;
    readonly byte* _p;

    public FrameHub(int camera)
    {
        _file = MemoryMappedFile.CreateOrOpen($@"Local\Telekadraj.1.{camera}", HeaderBytes + Buffers * FrameBytes + AudioSamples * 4);
        _view = _file.CreateViewAccessor();
        _view.SafeMemoryMappedViewHandle.AcquirePointer(ref _p);
        for (var i = 0; i < Buffers; i++) *(long*)(_p + 32 + i * 24) &= ~1L;
        *(uint*)_p = Magic;
        Live = false;
    }

    public bool Live
    {
        get => *(uint*)(_p + 4) != 0;
        set { Beat(); Volatile.Write(ref *(uint*)(_p + 4), value ? 1u : 0u); }
    }

    public void Beat() => Volatile.Write(ref *(long*)(_p + 8), Stopwatch.GetTimestamp());

    public bool Write(byte* src, string format, int w, int h, int rotation, bool mirror, bool bt709, bool fullRange)
    {
        if (w < 2 || h < 2 || (w & 1) != 0 || (h & 1) != 0 || w * h * 3 / 2 > FrameBytes) return false;
        var n = *(long*)(_p + 16);
        var i = (int)(n % Buffers);
        var f = _p + 32 + i * 24;
        Interlocked.Increment(ref *(long*)f);
        var swap = rotation is 90 or 270;
        *(int*)(f + 8) = swap ? h : w;
        *(int*)(f + 12) = swap ? w : h;
        *(int*)(f + 16) = bt709 ? 1 : 0;
        *(int*)(f + 20) = fullRange ? 1 : 0;
        Yuv.ToNv12(src, format, w, h, rotation, mirror, _p + HeaderBytes + (long)i * FrameBytes);
        Interlocked.Increment(ref *(long*)f);
        Volatile.Write(ref *(long*)(_p + 16), n + 1);
        Beat();
        return true;
    }

    public void SetDelay(int video, int audioLag)
    {
        Volatile.Write(ref *(int*)(_p + 108), audioLag);
        Volatile.Write(ref *(int*)(_p + 104), video);
    }

    public void WriteAudio(ReadOnlySpan<float> mono)
    {
        var pos = *(long*)(_p + 24);
        var ring = new Span<float>(_p + HeaderBytes + (long)Buffers * FrameBytes, AudioSamples);
        var at = (int)(pos % AudioSamples);
        var first = Math.Min(mono.Length, AudioSamples - at);
        mono[..first].CopyTo(ring[at..]);
        mono[first..].CopyTo(ring);
        Volatile.Write(ref *(long*)(_p + 24), pos + mono.Length);
    }

    public void Dispose()
    {
        Live = false;
        _view.SafeMemoryMappedViewHandle.ReleasePointer();
        _view.Dispose();
        _file.Dispose();
    }
}
