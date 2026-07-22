using System.Buffers;
using System.Diagnostics;
using System.Threading.Channels;
using PhoneCam.Core;

namespace PhoneCam.Media;

public sealed class DecodedVideoFrame : IDisposable
{
    private byte[]? _bgra;

    internal DecodedVideoFrame(int width, int height, byte[] bgra, int dataLength, long sequence)
    {
        Width = width;
        Height = height;
        _bgra = bgra;
        DataLength = dataLength;
        Sequence = sequence;
    }

    public int Width { get; }
    public int Height { get; }
    public int DataLength { get; }
    public long Sequence { get; }
    public byte[] Bgra => _bgra ?? throw new ObjectDisposedException(nameof(DecodedVideoFrame));

    public void Dispose()
    {
        var buffer = Interlocked.Exchange(ref _bgra, null);
        if (buffer is not null) ArrayPool<byte>.Shared.Return(buffer);
    }
}
public sealed record VideoPipelineMetrics(long ReceivedSamples, long DecodedFrames, long DecoderQueueDrops, long RelayQueueDrops);

public sealed record VideoTransform
{
    public VideoTransform(int rotationDegrees = 0, bool mirrorHorizontal = false)
    {
        if (rotationDegrees is not (0 or 90 or 180 or 270))
            throw new ArgumentOutOfRangeException(nameof(rotationDegrees), "Rotation must be 0, 90, 180 or 270 degrees.");
        RotationDegrees = rotationDegrees;
        MirrorHorizontal = mirrorHorizontal;
    }

    public int RotationDegrees { get; }
    public bool MirrorHorizontal { get; }
    public bool SwapsDimensions => RotationDegrees is 90 or 270;
    public string? FfmpegFilter
    {
        get
        {
            var rotation = RotationDegrees switch
            {
                0 => null,
                90 => "transpose=clock",
                180 => "hflip,vflip",
                270 => "transpose=cclock",
                _ => throw new InvalidOperationException(),
            };
            return (rotation, MirrorHorizontal) switch
            {
                (null, false) => null,
                (null, true) => "hflip",
                ({ } filter, false) => filter,
                ({ } filter, true) => filter + ",hflip",
            };
        }
    }
}

internal sealed record EncodedVideoSample(byte[] AnnexB, bool IsKeyFrame);

/// <summary>Feeds Annex-B H.264 to a low-latency FFmpeg decoder and to an OBS-compatible local UDP relay.</summary>
public sealed class FfmpegVideoPipeline : IAsyncDisposable
{
    public const string DefaultObsMediaSource = "udp://127.0.0.1:5600";
    private readonly VideoConfig _config;
    private readonly VideoTransform _transform;
    private readonly Channel<EncodedVideoSample> _decoderInput;
    private readonly Channel<EncodedVideoSample> _relayInput;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly DecoderRecoveryPolicy _recoveryPolicy = new();
    private readonly Process _decoder;
    private readonly Process _relay;
    private readonly Task _decoderFeedTask;
    private readonly Task _relayFeedTask;
    private readonly Task _decodeTask;
    private readonly Task _decoderErrorTask;
    private readonly Task _relayErrorTask;
    private readonly Task _watchdogTask;
    private volatile bool _relayAvailable = true;
    private string? _decoderDiagnostic;
    private string? _relayDiagnostic;
    private long _decodedSequence;
    private long _receivedSamples;
    private long _decoderQueueDrops;
    private long _relayQueueDrops;
    private long _lastInputTicks;
    private long _lastDecodedTicks;
    private long _lastRecoveryTicks;
    private int _decoderDropObserved;

    private static Channel<EncodedVideoSample> CreateInputChannel(Action<EncodedVideoSample> onDropped) =>
        Channel.CreateBounded(
        new BoundedChannelOptions(8)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false,
        }, onDropped);

    public FfmpegVideoPipeline(
        VideoConfig config,
        VideoTransform? transform = null,
        string? ffmpegPath = null,
        string? obsMediaSource = null)
    {
        if (!string.Equals(config.Codec, "H264", StringComparison.OrdinalIgnoreCase))
            throw new NotSupportedException($"MVP decoder supports H.264, not {config.Codec}.");
        if (config.Width <= 0 || config.Height <= 0 || config.Width > 7680 || config.Height > 4320)
            throw new ArgumentOutOfRangeException(nameof(config), "Invalid video dimensions.");
        _config = config;
        _transform = transform ?? new VideoTransform();
        var now = Stopwatch.GetTimestamp();
        _lastInputTicks = now;
        _lastDecodedTicks = now;
        _decoderInput = CreateInputChannel(_ =>
        {
            Interlocked.Increment(ref _decoderQueueDrops);
            Interlocked.Exchange(ref _decoderDropObserved, 1);
        });
        _relayInput = CreateInputChannel(_ => Interlocked.Increment(ref _relayQueueDrops));
        var executable = FfmpegLocator.Resolve(ffmpegPath);
        _decoder = StartDecoder(executable);
        _relay = StartRelay(executable, obsMediaSource ?? DefaultObsMediaSource);
        _decoderFeedTask = FeedAsync(_decoder, _decoderInput.Reader, required: true, _lifetime.Token);
        _relayFeedTask = FeedAsync(_relay, _relayInput.Reader, required: false, _lifetime.Token);
        _decodeTask = DecodeAsync(_lifetime.Token);
        _decoderErrorTask = DrainErrorsAsync(
            _decoder,
            line =>
            {
                _decoderDiagnostic = line;
                PipelineWarning?.Invoke($"Decoder: {line}");
            },
            _lifetime.Token);
        _relayErrorTask = DrainErrorsAsync(_relay, line => _relayDiagnostic = line, _lifetime.Token);
        _watchdogTask = WatchDecoderAsync(_lifetime.Token);
    }

    public event Action<DecodedVideoFrame>? FrameDecoded;
    public event Action<Exception>? PipelineError;
    public event Action<string>? PipelineWarning;
    public event Action<string>? RecoveryRequested;

    public int OutputWidth => _transform.SwapsDimensions ? _config.Height : _config.Width;
    public int OutputHeight => _transform.SwapsDimensions ? _config.Width : _config.Height;

    public VideoPipelineMetrics Metrics => new(
        Interlocked.Read(ref _receivedSamples),
        Interlocked.Read(ref _decodedSequence),
        Interlocked.Read(ref _decoderQueueDrops),
        Interlocked.Read(ref _relayQueueDrops));

    public bool TryWrite(ReadOnlySpan<byte> annexB, bool isKeyFrame = false)
    {
        if (_lifetime.IsCancellationRequested) return false;
        var sample = new EncodedVideoSample(annexB.ToArray(), isKeyFrame);
        Interlocked.Increment(ref _receivedSamples);
        Interlocked.Exchange(ref _lastInputTicks, Stopwatch.GetTimestamp());
        var decoderAccepted = _decoderInput.Writer.TryWrite(sample);
        if (_relayAvailable) _relayInput.Writer.TryWrite(sample);
        return decoderAccepted;
    }

    private Process StartDecoder(string executable)
    {
        var arguments = new List<string>
        {
            "-hide_banner", "-loglevel", "warning", "-fflags", "+nobuffer+genpts", "-flags", "low_delay",
            "-analyzeduration", "100000", "-probesize", "32768", "-r", _config.Fps.ToString(),
            "-f", "h264", "-i", "pipe:0", "-an",
        };
        // Always scale to the configured dimensions here, even with no rotation/mirror filter:
        // the raw-frame reader below expects exactly OutputWidth*OutputHeight*4 bytes per frame.
        // A capture path that actually encodes at a different resolution than VIDEO_CONFIG
        // declared (which WebRTC's own capturer can do -- it picks the closest size the camera
        // supports, not necessarily an exact match) would otherwise misalign every fixed-size
        // read against real frame boundaries: several real frames' worth of bytes accumulate
        // before one "frame" completes, showing as a low, wrong decode FPS with torn images
        // instead of a clean picture.
        arguments.Add("-vf");
        arguments.Add(BuildDecoderFilter());
        arguments.AddRange(["-fps_mode", "passthrough", "-flush_packets", "1", "-f", "rawvideo", "-pix_fmt", "bgra", "pipe:1"]);
        return StartProcess(executable, arguments, redirectOutput: true);
    }

    private string BuildDecoderFilter()
    {
        var scale = $"scale={_config.Width}:{_config.Height}";
        return _transform.FfmpegFilter is { } filter ? $"{scale},{filter}" : scale;
    }

    private Process StartRelay(string executable, string output)
    {
        var arguments = new List<string>
        {
            "-hide_banner", "-loglevel", "warning", "-fflags", "+nobuffer+genpts", "-flags", "low_delay",
            "-analyzeduration", "100000", "-probesize", "32768", "-r", _config.Fps.ToString(),
            "-f", "h264", "-i", "pipe:0", "-an",
        };
        if (_transform.FfmpegFilter is null)
        {
            arguments.AddRange(["-c:v", "copy"]);
        }
        else
        {
            AddVideoFilter(arguments);
            arguments.AddRange([
                "-c:v", "libx264", "-preset", "ultrafast", "-tune", "zerolatency",
                "-pix_fmt", "yuv420p", "-g", _config.Fps.ToString(), "-keyint_min", _config.Fps.ToString(),
                "-sc_threshold", "0", "-bf", "0",
            ]);
        }
        arguments.AddRange(["-flush_packets", "1", "-muxdelay", "0", "-muxpreload", "0", "-f", "mpegts", output + "?pkt_size=1316"]);
        return StartProcess(executable, arguments, redirectOutput: false);
    }

    private void AddVideoFilter(ICollection<string> arguments)
    {
        if (_transform.FfmpegFilter is not { } filter) return;
        arguments.Add("-vf");
        arguments.Add(filter);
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
        ChannelReader<EncodedVideoSample> input,
        bool required,
        CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var sample in input.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                await process.StandardInput.BaseStream.WriteAsync(sample.AnnexB, cancellationToken).ConfigureAwait(false);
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
        var frameBytes = checked(OutputWidth * OutputHeight * 4);
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var buffer = ArrayPool<byte>.Shared.Rent(frameBytes);
                try
                {
                    await _decoder.StandardOutput.BaseStream
                        .ReadExactlyAsync(buffer.AsMemory(0, frameBytes), cancellationToken)
                        .ConfigureAwait(false);
                    var frame = new DecodedVideoFrame(
                        OutputWidth,
                        OutputHeight,
                        buffer,
                        frameBytes,
                        Interlocked.Increment(ref _decodedSequence));
                    buffer = null!;
                    if (FrameDecoded is { } handler) handler(frame); else frame.Dispose();
                    Interlocked.Exchange(ref _lastDecodedTicks, Stopwatch.GetTimestamp());
                }
                finally
                {
                    if (buffer is not null) ArrayPool<byte>.Shared.Return(buffer);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (EndOfStreamException exception) when (!_lifetime.IsCancellationRequested) { PipelineError?.Invoke(exception); }
        catch (Exception exception) { PipelineError?.Invoke(exception); }
    }

    private async Task WatchDecoderAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                var now = Stopwatch.GetTimestamp();
                var dropped = Interlocked.Exchange(ref _decoderDropObserved, 0) == 1;
                if (!_recoveryPolicy.ShouldRequestKeyFrame(
                        now,
                        Interlocked.Read(ref _lastInputTicks),
                        Interlocked.Read(ref _lastDecodedTicks),
                        Interlocked.Read(ref _lastRecoveryTicks),
                        dropped))
                {
                    continue;
                }

                Interlocked.Exchange(ref _lastRecoveryTicks, now);
                RecoveryRequested?.Invoke(dropped
                    ? "Decoder kuyruğu kare düşürdü; otomatik keyframe isteniyor."
                    : "Video verisi geliyor ancak decoder görüntüsü ilerlemiyor; otomatik keyframe isteniyor.");
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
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
                _relayErrorTask,
                _watchdogTask).ConfigureAwait(false);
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
