using PhoneCam.Core;

namespace PhoneCam.Network;

/// <summary>
/// One authenticated phone's signaling and media channel. Introduced for multi-device support
/// (docs/transport-evolution.md phase T4): each connected phone gets its own session instead of
/// a single server-wide connection, so multiple phones can stream concurrently.
/// </summary>
public sealed class ConnectedPhoneSession : ISignalingTransport, IMediaTransport, IAsyncDisposable
{
    private readonly ProtocolConnection _connection;

    internal ConnectedPhoneSession(string phoneId, string phoneName, string remoteAddress, ProtocolConnection connection)
    {
        PhoneId = phoneId;
        PhoneName = phoneName;
        RemoteAddress = remoteAddress;
        _connection = connection;
    }

    public string SessionId { get; } = Guid.NewGuid().ToString("N");
    public string PhoneId { get; }
    public string PhoneName { get; }
    public string RemoteAddress { get; }
    public DateTimeOffset ConnectedAt { get; } = DateTimeOffset.UtcNow;

    public event Action<VideoConfig>? VideoConfigured;
    public event Action<AudioConfig>? AudioConfigured;
    public event Action<DeviceTelemetry>? TelemetryReceived;
    public event Action<WireError>? RemoteError;
    public event Action<SdpMessage>? SdpOfferReceived;
    public event Action<IceCandidateMessage>? IceCandidateReceived;
    public event Action<ProtocolFrame>? VideoNalReceived;
    public event Action<ProtocolFrame>? AudioPcmReceived;

    internal void RaiseVideoConfigured(VideoConfig config) => VideoConfigured?.Invoke(config);
    internal void RaiseAudioConfigured(AudioConfig config) => AudioConfigured?.Invoke(config);
    internal void RaiseTelemetryReceived(DeviceTelemetry telemetry) => TelemetryReceived?.Invoke(telemetry);
    internal void RaiseRemoteError(WireError error) => RemoteError?.Invoke(error);
    internal void RaiseSdpOfferReceived(SdpMessage offer) => SdpOfferReceived?.Invoke(offer);
    internal void RaiseIceCandidateReceived(IceCandidateMessage candidate) => IceCandidateReceived?.Invoke(candidate);
    internal void RaiseVideoNalReceived(ProtocolFrame frame) => VideoNalReceived?.Invoke(frame);
    internal void RaiseAudioPcmReceived(ProtocolFrame frame) => AudioPcmReceived?.Invoke(frame);

    public ValueTask SendControlAsync(ControlMessage control, CancellationToken cancellationToken = default) =>
        _connection.WriteAsync(ProtocolFrame.Json(ProtocolFrameType.Control, control), cancellationToken);

    public ValueTask SendSdpAnswerAsync(string sdp, CancellationToken cancellationToken = default) =>
        _connection.WriteAsync(WebRtcSignalingCodec.AnswerFrame(sdp), cancellationToken);

    public ValueTask SendIceCandidateAsync(IceCandidateMessage candidate, CancellationToken cancellationToken = default) =>
        _connection.WriteAsync(WebRtcSignalingCodec.IceCandidateFrame(candidate), cancellationToken);

    internal ValueTask<ProtocolFrame> ReadAsync(CancellationToken cancellationToken) => _connection.ReadAsync(cancellationToken);

    internal ValueTask WriteAsync(ProtocolFrame frame, CancellationToken cancellationToken) => _connection.WriteAsync(frame, cancellationToken);

    public ValueTask DisposeAsync() => _connection.DisposeAsync();
}
