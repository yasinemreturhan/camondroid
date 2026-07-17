using System.Diagnostics;
using System.Threading.Channels;
using PhoneCam.Core;

namespace PhoneCam.Media;

public sealed record DecodedVideoFrame(int Width, int Height, byte[] Bgra, long Sequence);

/// <summary>Feeds Annex-B H.264 to a low-latency FFmpeg decoder and to an OBS-compatible local UDP relay.</summary>
public sealed class FfmpegVideoPipeline : IAsyncDisposable
{
    public const string DefaultObsMediaSource = "udp://127.0.0.1:5600";
    private readonly VideoConfig _config;
    private readonly Channel<byte[]> _input = Channel.CreateBounded<byte[]>(
        new BoundedChannelOptions(8)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false,
        });
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Process _decoder;
    private readonly Process _relay;
    private readonly Task _feedTask;
    private readonly Task _decodeTask;
    private long _decodedSequence;

    public FfmpegVideoPipeline(VideoConfig config, string? ffmpegPath = null, string? obsMediaSource = null)
    {
        if (!string.Equals(config.Codec, "H264", StringComparison.OrdinalIgnoreCase))
            throw new NotSupportedException($"MVP decoder supports H.264, not {config.Codec}.");
        if (config.Width <= 0 || config.Height <= 0 || config.Width > 7680 || config.Height > 4320)
            throw new ArgumentOutOfRangeException(nameof(config), "Invalid video dimensions.");
        _config = config;
        var executable = FfmpegLocator.Resolve(ffmpegPath);
        _decoder = StartDecoder(executable);
        _relay = StartRelay(executable, obsMediaSource ?? DefaultObsMediaSource);
        _feedTask = FeedAsync(_lifetime.Token);
        _decodeTask = DecodeAsync(_lifetime.Token);
        _ = DrainErrorsAsync(_decoder, _lifetime.Token);
        _ = DrainErrorsAsync(_relay, _lifetime.Token);
    }

    public event Action<DecodedVideoFrame>? FrameDecoded;
    public event Action<Exception>? PipelineError;

    public bool TryWrite(ReadOnlySpan<byte> annexB) => !_lifetime.IsCancellationRequested && _input.Writer.TryWrite(annexB.ToArray());

    private Process StartDecoder(string executable)
    {
        var arguments = new[]
        {
            "-hide_banner", "-loglevel", "warning", "-fflags", "nobuffer", "-flags", "low_delay",
            "-analyzeduration", "0", "-probesize", "32", "-f", "h264", "-i", "pipe:0",
            "-an", "-f", "rawvideo", "-pix_fmt", "bgra", "pipe:1",
        };
        return StartProcess(executable, arguments, redirectOutput: true);
    }

    private static Process StartRelay(string executable, string output)
    {
        var arguments = new[]
        {
            "-hide_banner", "-loglevel", "warning", "-fflags", "nobuffer", "-flags", "low_delay",
            "-analyzeduration", "0", "-probesize", "32", "-f", "h264", "-i", "pipe:0",
            "-an", "-c:v", "copy", "-f", "mpegts", output + "?pkt_size=1316",
        };
        return StartProcess(executable, arguments, redirectOutput: false);
    }

    private static Process StartProcess(string executable, IEnumerable<string> arguments, bool redirectOutput)
    {
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = redirectOutput,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        var process = new Process { StartInfo = start, EnableRaisingEvents = true };
        if (!process.Start()) throw new InvalidOperationException("FFmpeg could not be started.");
        return process;
    }

    private async Task FeedAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var nal in _input.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                await _decoder.StandardInput.BaseStream.WriteAsync(nal, cancellationToken).ConfigureAwait(false);
                await _relay.StandardInput.BaseStream.WriteAsync(nal, cancellationToken).ConfigureAwait(false);
                await _decoder.StandardInput.BaseStream.FlushAsync(cancellationToken).ConfigureAwait(false);
                await _relay.StandardInput.BaseStream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception exception) { PipelineError?.Invoke(exception); }
    }

    private async Task DecodeAsync(CancellationToken cancellationToken)
    {
        var frameBytes = checked(_config.Width * _config.Height * 4);
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var frame = new byte[frameBytes];
                await _decoder.StandardOutput.BaseStream.ReadExactlyAsync(frame, cancellationToken).ConfigureAwait(false);
                FrameDecoded?.Invoke(new DecodedVideoFrame(
                    _config.Width,
                    _config.Height,
                    frame,
                    Interlocked.Increment(ref _decodedSequence)));
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (EndOfStreamException exception) when (!_lifetime.IsCancellationRequested) { PipelineError?.Invoke(exception); }
        catch (Exception exception) { PipelineError?.Invoke(exception); }
    }

    private static async Task DrainErrorsAsync(Process process, CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested && !process.HasExited)
                _ = await process.StandardError.ReadLineAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
    }

    public async ValueTask DisposeAsync()
    {
        _input.Writer.TryComplete();
        _lifetime.Cancel();
        TryCloseInput(_decoder);
        TryCloseInput(_relay);
        TryStop(_decoder);
        TryStop(_relay);
        try { await Task.WhenAll(_feedTask, _decodeTask).ConfigureAwait(false); }
        catch (OperationCanceledException) { }
        _decoder.Dispose();
        _relay.Dispose();
        _lifetime.Dispose();
    }

    private static void TryCloseInput(Process process)
    {
        try { process.StandardInput.Close(); }
        catch (InvalidOperationException) { }
    }

    private static void TryStop(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException) { }
    }
}

public static class FfmpegLocator
{
    public static string Resolve(string? configuredPath = null)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath) && File.Exists(configuredPath)) return configuredPath;
        var bundled = Path.Combine(AppContext.BaseDirectory, "ffmpeg", "ffmpeg.exe");
        if (OperatingSystem.IsWindows() && File.Exists(bundled)) return bundled;
        var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        var executableName = OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";
        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(directory.Trim(), executableName);
            if (File.Exists(candidate)) return candidate;
        }
        throw new FileNotFoundException(
            "FFmpeg bulunamadı. ffmpeg.exe dosyasını uygulamanın ffmpeg klasörüne koyun veya PATH'e ekleyin.");
    }
}
