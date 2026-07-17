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
    private readonly Channel<byte[]> _decoderInput = CreateInputChannel();
    private readonly Channel<byte[]> _relayInput = CreateInputChannel();
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Process _decoder;
    private readonly Process _relay;
    private readonly Task _decoderFeedTask;
    private readonly Task _relayFeedTask;
    private readonly Task _decodeTask;
    private readonly Task _decoderErrorTask;
    private readonly Task _relayErrorTask;
    private volatile bool _relayAvailable = true;
    private string? _decoderDiagnostic;
    private string? _relayDiagnostic;
    private long _decodedSequence;

    private static Channel<byte[]> CreateInputChannel() => Channel.CreateBounded<byte[]>(
        new BoundedChannelOptions(8)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false,
        });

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
        _decoderFeedTask = FeedAsync(_decoder, _decoderInput.Reader, required: true, _lifetime.Token);
        _relayFeedTask = FeedAsync(_relay, _relayInput.Reader, required: false, _lifetime.Token);
        _decodeTask = DecodeAsync(_lifetime.Token);
        _decoderErrorTask = DrainErrorsAsync(_decoder, line => _decoderDiagnostic = line, _lifetime.Token);
        _relayErrorTask = DrainErrorsAsync(_relay, line => _relayDiagnostic = line, _lifetime.Token);
    }

    public event Action<DecodedVideoFrame>? FrameDecoded;
    public event Action<Exception>? PipelineError;
    public event Action<string>? PipelineWarning;

    public bool TryWrite(ReadOnlySpan<byte> annexB)
    {
        if (_lifetime.IsCancellationRequested) return false;
        var sample = annexB.ToArray();
        var decoderAccepted = _decoderInput.Writer.TryWrite(sample);
        if (_relayAvailable) _relayInput.Writer.TryWrite(sample);
        return decoderAccepted;
    }

    private Process StartDecoder(string executable)
    {
        var arguments = new[]
        {
            "-hide_banner", "-loglevel", "warning", "-fflags", "+nobuffer+genpts", "-flags", "low_delay",
            "-analyzeduration", "100000", "-probesize", "32768", "-r", _config.Fps.ToString(),
            "-f", "h264", "-i", "pipe:0", "-an", "-fps_mode", "passthrough",
            "-flush_packets", "1", "-f", "rawvideo", "-pix_fmt", "bgra", "pipe:1",
        };
        return StartProcess(executable, arguments, redirectOutput: true);
    }

    private Process StartRelay(string executable, string output)
    {
        var arguments = new[]
        {
            "-hide_banner", "-loglevel", "warning", "-fflags", "+nobuffer+genpts", "-flags", "low_delay",
            "-analyzeduration", "100000", "-probesize", "32768", "-r", _config.Fps.ToString(),
            "-f", "h264", "-i", "pipe:0", "-an", "-c:v", "copy", "-flush_packets", "1",
            "-muxdelay", "0", "-muxpreload", "0", "-f", "mpegts", output + "?pkt_size=1316",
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

    private async Task FeedAsync(
        Process process,
        ChannelReader<byte[]> input,
        bool required,
        CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var nal in input.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                await process.StandardInput.BaseStream.WriteAsync(nal, cancellationToken).ConfigureAwait(false);
                await process.StandardInput.BaseStream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception exception)
        {
            var component = required ? "FFmpeg decoder" : "OBS relay";
            var diagnostic = required ? _decoderDiagnostic : _relayDiagnostic;
            var message = string.IsNullOrWhiteSpace(diagnostic)
                ? $"{component} input pipe closed."
                : $"{component} input pipe closed: {diagnostic}";
            if (required)
            {
                PipelineError?.Invoke(new IOException(message, exception));
            }
            else
            {
                _relayAvailable = false;
                PipelineWarning?.Invoke(message + " Windows preview will continue.");
            }
        }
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

    private static async Task DrainErrorsAsync(
        Process process,
        Action<string> onDiagnostic,
        CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var line = await process.StandardError.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (line is null) break;
                if (!string.IsNullOrWhiteSpace(line)) onDiagnostic(line);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
    }

    public async ValueTask DisposeAsync()
    {
        _decoderInput.Writer.TryComplete();
        _relayInput.Writer.TryComplete();
        _lifetime.Cancel();
        TryCloseInput(_decoder);
        TryCloseInput(_relay);
        TryStop(_decoder);
        TryStop(_relay);
        try
        {
            await Task.WhenAll(
                _decoderFeedTask,
                _relayFeedTask,
                _decodeTask,
                _decoderErrorTask,
                _relayErrorTask).ConfigureAwait(false);
        }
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
