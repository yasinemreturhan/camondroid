using PhoneCam.Core;

namespace PhoneCam.Network;

/// <summary>
/// Pairing/auth/config/control/telemetry channel for the active phone session. Stays on
/// pinned TLS regardless of which <see cref="IMediaTransport"/> carries video/audio (see
/// docs/transport-evolution.md).
/// </summary>
public interface ISignalingTransport
{
    event Action<VideoConfig>? VideoConfigured;
    event Action<AudioConfig>? AudioConfigured;
    event Action<DeviceTelemetry>? TelemetryReceived;
    event Action<WireError>? RemoteError;

    ValueTask SendControlAsync(ControlMessage control, CancellationToken cancellationToken = default);
}

/// <summary>
/// Inbound video/audio media channel, deliberately separate from <see cref="ISignalingTransport"/>
/// so a WebRTC RTP/DTLS-SRTP implementation can replace only this half of the session (see
/// docs/transport-evolution.md, phase T1).
/// </summary>
public interface IMediaTransport
{
    event Action<ProtocolFrame>? VideoNalReceived;
    event Action<ProtocolFrame>? AudioPcmReceived;
}
