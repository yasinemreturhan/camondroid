using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using PhoneCam.Core;
using PhoneCam.Security;

namespace PhoneCam.Network;

public sealed class PhoneCamServer : IAsyncDisposable, ISignalingTransport, IMediaTransport
{
    private readonly DesktopIdentity _identity;
    private readonly IPairedDeviceStore _pairedDevices;
    private readonly PairingOfferManager _offers;
    private readonly ConcurrentDictionary<int, Task> _clients = new();
    private readonly object _activeGate = new();
    private TcpListener? _listener;
    private CancellationTokenSource? _lifetime;
    private ProtocolConnection? _activeConnection;
    private int _clientSequence;

    public PhoneCamServer(DesktopIdentity identity, IPairedDeviceStore pairedDevices, PairingOfferManager offers)
    {
        _identity = identity;
        _pairedDevices = pairedDevices;
        _offers = offers;
    }

    public event Action<PairedDevice>? PairingCompleted;
    public event Action<ConnectedPhone>? PhoneConnected;
    public event Action? PhoneDisconnected;
    public event Action<VideoConfig>? VideoConfigured;
    public event Action<ProtocolFrame>? VideoNalReceived;
    public event Action<AudioConfig>? AudioConfigured;
    public event Action<ProtocolFrame>? AudioPcmReceived;
    public event Action<WireError>? RemoteError;
    public event Action<DeviceTelemetry>? TelemetryReceived;
    public event Action<SdpMessage>? SdpOfferReceived;
    public event Action<IceCandidateMessage>? IceCandidateReceived;
    public event Action<Exception>? ServerError;

    public int Port { get; private set; }

    public Task StartAsync(int port, CancellationToken cancellationToken = default)
    {
        if (_listener is not null) throw new InvalidOperationException("Server is already running.");
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _listener = new TcpListener(IPAddress.Any, port);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = AcceptLoopAsync(_lifetime.Token);
        return Task.CompletedTask;
    }

    public PairingOffer CreatePairingOffer(TimeSpan? lifetime = null) => _offers.Create(
        PairingOfferManager.FindLocalIpv4(), Port, _identity.CertificateSha256, lifetime);

    public PairingOffer CreatePairingOffer(string advertisedHost, TimeSpan? lifetime = null)
    {
        if (!IPAddress.TryParse(advertisedHost, out var address) || address.AddressFamily != AddressFamily.InterNetwork)
            throw new ArgumentException("Pairing host must be a valid IPv4 address.", nameof(advertisedHost));
        if (IPAddress.IsLoopback(address))
            throw new ArgumentException("Pairing host cannot be a loopback address.", nameof(advertisedHost));
        return _offers.Create(address.ToString(), Port, _identity.CertificateSha256, lifetime);
    }

    public async ValueTask SendControlAsync(ControlMessage control, CancellationToken cancellationToken = default)
    {
        ProtocolConnection? connection;
        lock (_activeGate) connection = _activeConnection;
        if (connection is null) throw new InvalidOperationException("No authenticated phone is connected.");
        await connection.WriteAsync(ProtocolFrame.Json(ProtocolFrameType.Control, control), cancellationToken)
            .ConfigureAwait(false);
    }

    public async ValueTask SendSdpAnswerAsync(string sdp, CancellationToken cancellationToken = default)
    {
        ProtocolConnection? connection;
        lock (_activeGate) connection = _activeConnection;
        if (connection is null) throw new InvalidOperationException("No authenticated phone is connected.");
        await connection.WriteAsync(WebRtcSignalingCodec.AnswerFrame(sdp), cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask SendIceCandidateAsync(IceCandidateMessage candidate, CancellationToken cancellationToken = default)
    {
        ProtocolConnection? connection;
        lock (_activeGate) connection = _activeConnection;
        if (connection is null) throw new InvalidOperationException("No authenticated phone is connected.");
        await connection.WriteAsync(WebRtcSignalingCodec.IceCandidateFrame(candidate), cancellationToken).ConfigureAwait(false);
    }

    private async Task AcceptLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var client = await _listener!.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
                client.NoDelay = true;
                var id = Interlocked.Increment(ref _clientSequence);
                var task = HandleClientAsync(client, cancellationToken);
                _clients[id] = task;
                _ = task.ContinueWith(
                    completed =>
                    {
                        _clients.TryRemove(id, out _);
                        if (completed.Exception is not null) ServerError?.Invoke(completed.Exception.GetBaseException());
                    },
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception exception) { ServerError?.Invoke(exception); }
    }

    private async Task HandleClientAsync(TcpClient tcpClient, CancellationToken cancellationToken)
    {
        await using var networkStream = tcpClient.GetStream();
        await using var sslStream = new SslStream(networkStream, leaveInnerStreamOpen: false);
        using (tcpClient)
        {
            await sslStream.AuthenticateAsServerAsync(
                new SslServerAuthenticationOptions
                {
                    ServerCertificate = _identity.Certificate,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    ClientCertificateRequired = false,
                },
                cancellationToken).ConfigureAwait(false);

            await using var connection = new ProtocolConnection(sslStream);
            var first = await connection.ReadAsync(cancellationToken).ConfigureAwait(false);
            switch (first.Type)
            {
                case ProtocolFrameType.PairRequest:
                    await HandlePairingAsync(connection, first, cancellationToken).ConfigureAwait(false);
                    break;
                case ProtocolFrameType.AuthRequest:
                    await HandleAuthenticatedSessionAsync(connection, first, tcpClient, cancellationToken).ConfigureAwait(false);
                    break;
                default:
                    await connection.WriteAsync(
                        ProtocolFrame.Json(ProtocolFrameType.Error, new WireError("AUTH_REQUIRED", "Pairing or authentication is required.", false)),
                        cancellationToken).ConfigureAwait(false);
                    break;
            }
        }
    }

    private async Task HandlePairingAsync(ProtocolConnection connection, ProtocolFrame frame, CancellationToken cancellationToken)
    {
        var request = frame.Deserialize<PairRequest>();
        if (request.Version != PhoneCamProtocol.Version || !_offers.TryConsume(request.Nonce, request.OneTimeSecret))
        {
            await connection.WriteAsync(
                ProtocolFrame.Json(ProtocolFrameType.Error, new WireError("PAIRING_REJECTED", "Pairing offer is invalid or expired.", false)),
                cancellationToken).ConfigureAwait(false);
            return;
        }

        var token = PairingOfferManager.RandomToken(32);
        var paired = new PairedDevice(
            request.PhoneId,
            SanitizeName(request.PhoneName),
            PairingOfferManager.Sha256(token),
            DateTimeOffset.UtcNow);
        _pairedDevices.Save(paired);
        await connection.WriteAsync(
            ProtocolFrame.Json(
                ProtocolFrameType.PairAck,
                new PairAck(PhoneCamProtocol.Version, _identity.ComputerId, _identity.ComputerName, token)),
            cancellationToken).ConfigureAwait(false);
        PairingCompleted?.Invoke(paired);
    }

    private async Task HandleAuthenticatedSessionAsync(
        ProtocolConnection connection,
        ProtocolFrame first,
        TcpClient tcpClient,
        CancellationToken cancellationToken)
    {
        var request = first.Deserialize<AuthRequest>();
        var paired = _pairedDevices.Find(request.PhoneId);
        var tokenHash = PairingOfferManager.Sha256(request.DeviceToken);
        var credentialAccepted = request.Version == PhoneCamProtocol.Version && paired is not null &&
            CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(paired.TokenSha256),
                Encoding.ASCII.GetBytes(tokenHash));
        var accepted = false;
        if (credentialAccepted)
        {
            lock (_activeGate)
            {
                if (_activeConnection is null)
                {
                    _activeConnection = connection;
                    accepted = true;
                }
            }
        }
        var sessionId = Guid.NewGuid().ToString("N");
        var acknowledgement = ProtocolFrame.Json(
            ProtocolFrameType.AuthAck,
            new AuthAck(
                accepted,
                sessionId,
                _identity.ComputerName,
                accepted ? null : credentialAccepted ? "Another phone session is active." : "Device token was rejected."));
        if (!accepted)
        {
            await connection.WriteAsync(acknowledgement, cancellationToken).ConfigureAwait(false);
            return;
        }
        var connectedNotified = false;
        try
        {
            await connection.WriteAsync(acknowledgement, cancellationToken).ConfigureAwait(false);
            PhoneConnected?.Invoke(new ConnectedPhone(
                request.PhoneId,
                SanitizeName(request.PhoneName),
                DateTimeOffset.UtcNow,
                tcpClient.Client.RemoteEndPoint?.ToString() ?? "unknown"));
            connectedNotified = true;
            while (!cancellationToken.IsCancellationRequested)
            {
                var frame = await connection.ReadAsync(cancellationToken).ConfigureAwait(false);
                switch (frame.Type)
                {
                    case ProtocolFrameType.VideoConfig:
                        VideoConfigured?.Invoke(frame.Deserialize<VideoConfig>());
                        break;
                    case ProtocolFrameType.VideoNal:
                        VideoNalReceived?.Invoke(frame);
                        break;
                    case ProtocolFrameType.Telemetry:
                        TelemetryReceived?.Invoke(frame.Deserialize<DeviceTelemetry>());
                        break;
                    case ProtocolFrameType.AudioConfig:
                        AudioConfigured?.Invoke(frame.Deserialize<AudioConfig>());
                        break;
                    case ProtocolFrameType.AudioPcm:
                        AudioPcmReceived?.Invoke(frame);
                        break;
                    case ProtocolFrameType.SdpOffer:
                        SdpOfferReceived?.Invoke(WebRtcSignalingCodec.DecodeSdp(frame));
                        break;
                    case ProtocolFrameType.IceCandidate:
                        IceCandidateReceived?.Invoke(WebRtcSignalingCodec.DecodeIceCandidate(frame));
                        break;
                    case ProtocolFrameType.Ping:
                        await connection.WriteAsync(
                            new ProtocolFrame(ProtocolFrameType.Pong, frame.Flags, frame.TimestampUs, frame.Sequence, frame.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    case ProtocolFrameType.End:
                        return;
                    case ProtocolFrameType.Error:
                        RemoteError?.Invoke(frame.Deserialize<WireError>());
                        break;
                }
            }
        }
        finally
        {
            lock (_activeGate)
            {
                if (ReferenceEquals(_activeConnection, connection)) _activeConnection = null;
            }
            if (connectedNotified) PhoneDisconnected?.Invoke();
        }
    }

    private static string SanitizeName(string value)
    {
        var clean = new string(value.Where(character => !char.IsControl(character)).Take(80).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(clean) ? "Android phone" : clean;
    }

    public async ValueTask DisposeAsync()
    {
        _lifetime?.Cancel();
        _listener?.Stop();
        ProtocolConnection? connection;
        lock (_activeGate)
        {
            connection = _activeConnection;
            _activeConnection = null;
        }
        if (connection is not null) await connection.DisposeAsync().ConfigureAwait(false);
        if (_clients.Count > 0)
        {
            try { await Task.WhenAll(_clients.Values).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            catch (IOException) { }
        }
        _lifetime?.Dispose();
    }
}
