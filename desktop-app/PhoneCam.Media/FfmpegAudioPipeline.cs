using System.Diagnostics;
using System.Threading.Channels;
using PhoneCam.Core;

namespace PhoneCam.Media;

public sealed record AudioPipelineMetrics(long ReceivedFrames, long QueueDrops, int PeakPercent);

/// <summary>Relays secure mono PCM from the phone as low-delay Opus/Ogg for an OBS Media Source.</summary>
public sealed class FfmpegAudioPipeline : IAsyncDisposable
{
    public const string DefaultObsAudioSource = "udp://127.0.0.1:5602";
    private readonly Channel<byte[]> _input;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Process _encoder;
    private readonly Task _feedTask;
    private readonly Task _errorTask;
    private long _receivedFrames;
    private long _queueDrops;
    private int _peakPercent;
    private string? _diagnostic;

    public FfmpegAudioPipeline(AudioConfig config, string? ffmpegPath = null, string? output = null)
    {
        Validate(config);
        _input = Channel.CreateBounded<byte[]>(
            new BoundedChannelOptions(8)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = false,
            },
            _ => Interlocked.Increment(ref _queueDrops));
        var executable = FfmpegLocator.Resolve(ffmpegPath);
        _encoder = StartEncoder(executable, config, output ?? DefaultObsAudioSource);
        _feedTask = FeedAsync(_lifetime.Token);
        _errorTask = DrainErrorsAsync(_lifetime.Token);
    }

    public event Action<Exception>? PipelineError;
    public AudioPipelineMetrics Metrics => new(
        Interlocked.Read(ref _receivedFrames),
        Interlocked.Read(ref _queueDrops),
        Volatile.Read(ref _peakPercent));

    public bool TryWrite(ReadOnlySpan<byte> pcm)
    {
        if (_lifetime.IsCancellationRequested || pcm.IsEmpty) return false;
        Volatile.Write(ref _peakPercent, CalculatePeakPercent(pcm));
        Interlocked.Increment(ref _receivedFrames);
        return _input.Writer.TryWrite(pcm.ToArray());
    }

    public static int CalculatePeakPercent(ReadOnlySpan<byte> pcm)
    {
        var maximum = 0;
        for (var index = 0; index + 1 < pcm.Length; index += 2)
        {
            var sample = (short)(pcm[index] | pcm[index + 1] << 8);
            maximum = Math.Max(maximum, Math.Abs((int)sample));
        }
        return Math.Clamp((int)Math.Round(maximum / 32768d * 100), 0, 100);
    }

    private static void Validate(AudioConfig config)
    {
        if (!string.Equals(config.Codec, "PCM_S16LE", StringComparison.OrdinalIgnoreCase))
            throw new NotSupportedException($"Audio codec {config.Codec} is not supported.");
        if (config.SampleRate != 48_000 || config.Channels != 1 || config.BitsPerSample != 16)
            throw new NotSupportedException("MVP audio requires 48 kHz mono PCM16.");
    }

    private static Process StartEncoder(string executable, AudioConfig config, string output)
    {
        var arguments = new[]
        {
            "-hide_banner", "-loglevel", "warning", "-fflags", "+nobuffer",
            "-f", "s16le", "-ar", config.SampleRate.ToString(), "-ac", config.Channels.ToString(),
            "-i", "pipe:0", "-vn", "-c:a", "libopus", "-application", "lowdelay",
            "-frame_duration", "20", "-b:a", "96k", "-vbr", "on", "-compression_level", "5",
            "-flush_packets", "1", "-f", "ogg", output + "?pkt_size=1200",
        };
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        var process = new Process { StartInfo = start };
        if (!process.Start()) throw new InvalidOperationException("FFmpeg audio encoder could not be started.");
        return process;
    }

    private async Task FeedAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var frame in _input.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                await _encoder.StandardInput.BaseStream.WriteAsync(frame, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception exception)
        {
            var message = string.IsNullOrWhiteSpace(_diagnostic)
                ? "FFmpeg audio input pipe closed."
                : $"FFmpeg audio input pipe closed: {_diagnostic}";
            PipelineError?.Invoke(new IOException(message, exception));
        }
    }

    private async Task DrainErrorsAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var line = await _encoder.StandardError.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (line is null) break;
                if (!string.IsNullOrWhiteSpace(line)) _diagnostic = line;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
    }

    public async ValueTask DisposeAsync()
    {
        _input.Writer.TryComplete();
        _lifetime.Cancel();
        try { _encoder.StandardInput.Close(); } catch (InvalidOperationException) { }
        try { if (!_encoder.HasExited) _encoder.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
        try { await Task.WhenAll(_feedTask, _errorTask).ConfigureAwait(false); } catch (OperationCanceledException) { }
        _encoder.Dispose();
        _lifetime.Dispose();
    }
}
