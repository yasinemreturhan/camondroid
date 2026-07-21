using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PhoneCam.Core;
using PhoneCam.Media;
using PhoneCam.Network;
using PhoneCam.Obs;
using PhoneCam.Security;
using QRCoder;

namespace PhoneCam.App;

public partial class MainWindow : Window
{
    private readonly CancellationTokenSource _lifetime = new();
    private readonly DispatcherTimer _previewStatsTimer;
    private PhoneCamServer? _server;
    private WebRtcMediaTransport? _webRtcTransport;
    private FfmpegVideoPipeline? _videoPipeline;
    private FfmpegAudioPipeline? _audioPipeline;
    private WriteableBitmap? _previewBitmap;
    private VideoConfig? _lastVideoConfig;
    private int _rotationDegrees;
    private bool _mirrorHorizontal;
    private bool _torchEnabled;
    private bool _microphoneEnabled;
    private long _lastRenderedSequence;
    private long _presentedFrames;
    private long _supersededPreviewFrames;
    private DecodedVideoFrame? _latestDecodedFrame;
    private long _previousDecodedFrames;
    private long _previousPresentedFrames;
    private long _previousSupersededFrames;
    private bool _refreshingPairingAddresses;

    public MainWindow()
    {
        InitializeComponent();
        RefreshPairingAddresses();
        ObsUrlText.Text = ObsIntegration.MediaSourceUrl;
        ObsAudioUrlText.Text = ObsIntegration.AudioSourceUrl;
        ObsStatusText.Text = ObsIntegration.IsObsRunning() ? "OBS çalışıyor" : "OBS çalışmıyor";
        Loaded += Window_Loaded;
        CompositionTarget.Rendering += CompositionTarget_Rendering;
        _previewStatsTimer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, ShowPreviewStats, Dispatcher);
        _previewStatsTimer.Start();
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var identity = new DesktopIdentityStore().LoadOrCreate();
            _server = new PhoneCamServer(identity, new DpapiPairedDeviceStore(), new PairingOfferManager());
            _server.PairingCompleted += paired => OnUi(() =>
            {
                PhoneText.Text = $"{paired.PhoneName}\nEşleştirildi";
                StatusText.Text = "Telefon eşleştirildi; Android'den yayını başlatın.";
            });
            _server.PhoneConnected += phone => OnUi(() =>
            {
                ConnectionText.Text = "Bağlı";
                PhoneText.Text = $"{phone.PhoneName}\n{phone.RemoteAddress}";
                PreviewStatusText.Text = "Video bekleniyor";
                StatusText.Text = "Güvenli telefon bağlantısı kuruldu.";
            });
            _server.PhoneDisconnected += () => OnUi(() =>
            {
                ConnectionText.Text = "Bağlantı kesildi";
                WaitingPanel.Visibility = Visibility.Visible;
                PreviewStatusText.Text = "Telefon yeniden bağlanıyor";
                StatusText.Text = "Bağlantı kesildi; Android otomatik yeniden bağlanacak.";
                var previousWebRtc = _webRtcTransport;
                _webRtcTransport = null;
                _ = previousWebRtc?.DisposeAsync();
            });
            ISignalingTransport signaling = _server;
            IMediaTransport media = _server;
            signaling.VideoConfigured += config => OnUiAsync(() => ConfigureVideoAsync(config));
            media.VideoNalReceived += frame => _videoPipeline?.TryWrite(
                frame.Payload,
                (frame.Flags & ProtocolFrameFlags.KeyFrame) != 0);
            signaling.SdpOfferReceived += offer => OnUiAsync(() => HandleWebRtcOfferAsync(signaling, offer));
            signaling.IceCandidateReceived += candidate => _webRtcTransport?.AddRemoteIceCandidate(candidate);
            signaling.AudioConfigured += config => OnUiAsync(() => ConfigureAudioAsync(config));
            media.AudioPcmReceived += frame => _audioPipeline?.TryWrite(frame.Payload);
            signaling.TelemetryReceived += telemetry => OnUi(() => ShowTelemetry(telemetry));
            signaling.RemoteError += error => OnUi(() =>
            {
                if (error.Code == "TORCH_UNAVAILABLE")
                {
                    _torchEnabled = false;
                    TorchButton.Content = "Flaşı aç";
                }
                if (error.Code is "MICROPHONE_CAPTURE_FAILED" or "MICROPHONE_PERMISSION_REQUIRED")
                {
                    _microphoneEnabled = false;
                    MicrophoneButton.Content = "Mikrofonu aç";
                }
                StatusText.Text = error.Message;
            });
            _server.ServerError += exception => OnUi(() => StatusText.Text = $"Alıcı hatası: {FriendlyError(exception)}");
            await _server.StartAsync(45820, _lifetime.Token);
            ShowNewPairingOffer();
            StatusText.Text = "Alıcı hazır. QR kodunu Android uygulamasıyla tarayın.";
        }
        catch (Exception exception)
        {
            StatusText.Text = $"Başlatılamadı: {FriendlyError(exception)}";
        }
    }

    /// <summary>
    /// Experimental WebRTC video path (T2 spike, see docs/transport-evolution.md). The phone
    /// always offers; we answer and relay ICE over the existing pinned-TLS signaling channel.
    /// Video frames arrive through the same VideoNalReceived-style callback as the PCP1 path,
    /// so the decode/preview/OBS pipeline below is unchanged either way.
    /// </summary>
    private async Task HandleWebRtcOfferAsync(ISignalingTransport signaling, SdpMessage offer)
    {
        var previous = _webRtcTransport;
        _webRtcTransport = null;
        if (previous is not null) await previous.DisposeAsync();
        var transport = new WebRtcMediaTransport();
        _webRtcTransport = transport;
        transport.VideoNalReceived += frame => _videoPipeline?.TryWrite(
            frame.Payload,
            (frame.Flags & ProtocolFrameFlags.KeyFrame) != 0);
        transport.LocalIceCandidateGathered += candidate => _ = signaling.SendIceCandidateAsync(
            new IceCandidateMessage(PhoneCamProtocol.Version, candidate.sdpMid, candidate.sdpMLineIndex, candidate.ToString()),
            _lifetime.Token);
        try
        {
            var answerSdp = await transport.CreateAnswerAsync(offer.Sdp);
            await signaling.SendSdpAnswerAsync(answerSdp, _lifetime.Token);
            StatusText.Text = "WebRTC (deneysel) bağlantısı kuruluyor…";
        }
        catch (Exception exception)
        {
            StatusText.Text = $"WebRTC (deneysel) başarısız: {FriendlyError(exception)}";
        }
    }

    private async Task ConfigureAudioAsync(AudioConfig config)
    {
        if (_audioPipeline is not null) await _audioPipeline.DisposeAsync();
        try
        {
            _audioPipeline = new FfmpegAudioPipeline(config);
            _audioPipeline.PipelineError += exception =>
                OnUi(() => AudioStatusText.Text = $"Ses hatası: {exception.Message}");
            _microphoneEnabled = true;
            MicrophoneButton.IsEnabled = true;
            MicrophoneButton.Content = "Mikrofonu kapat";
            AudioStatusText.Text = $"Telefon mikrofonu · {config.SampleRate / 1_000} kHz mono · OBS Opus çıkışı aktif";
        }
        catch (Exception exception)
        {
            AudioStatusText.Text = $"Ses başlatılamadı: {FriendlyError(exception)}";
        }
    }

    private async Task ConfigureVideoAsync(VideoConfig config)
    {
        _lastVideoConfig = config;
        Interlocked.Exchange(ref _latestDecodedFrame, null)?.Dispose();
        _previousDecodedFrames = 0;
        _previousPresentedFrames = Interlocked.Read(ref _presentedFrames);
        _previousSupersededFrames = Interlocked.Read(ref _supersededPreviewFrames);
        if (_videoPipeline is not null) await _videoPipeline.DisposeAsync();
        try
        {
            _videoPipeline = new FfmpegVideoPipeline(config, new VideoTransform(_rotationDegrees, _mirrorHorizontal));
            _previewBitmap = new WriteableBitmap(
                _videoPipeline.OutputWidth,
                _videoPipeline.OutputHeight,
                96,
                96,
                PixelFormats.Bgra32,
                null);
            PreviewImage.Source = _previewBitmap;
            _videoPipeline.FrameDecoded += QueueLatestPreviewFrame;
            _videoPipeline.PipelineError += exception => OnUi(() => StatusText.Text = $"Video hatası: {exception.Message}");
            _videoPipeline.PipelineWarning += warning => OnUi(() => ObsStatusText.Text = warning);
            _videoPipeline.RecoveryRequested += reason => _ = RequestDecoderRecoveryAsync(reason);
            VideoText.Text = $"{config.Width}×{config.Height} · {config.Fps} FPS\nH.264 · {config.BitrateKbps:N0} kbps · dönüş {_rotationDegrees}° · ayna {(_mirrorHorizontal ? "açık" : "kapalı")}";
            WaitingPanel.Visibility = Visibility.Collapsed;
            StatusText.Text = "H.264 akışı alınıyor; OBS yerel çıkışı aktif.";
        }
        catch (Exception exception)
        {
            WaitingPanel.Visibility = Visibility.Visible;
            PreviewStatusText.Text = "Decoder başlatılamadı";
            StatusText.Text = FriendlyError(exception);
        }
    }

    private void RenderFrame(DecodedVideoFrame frame)
    {
        try
        {
            if (_previewBitmap is null || frame.Width != _previewBitmap.PixelWidth || frame.Height != _previewBitmap.PixelHeight) return;
            _previewBitmap.WritePixels(
                new Int32Rect(0, 0, frame.Width, frame.Height),
                frame.Bgra,
                checked(frame.Width * 4),
                0);
            _lastRenderedSequence = frame.Sequence;
            Interlocked.Increment(ref _presentedFrames);
        }
        finally
        {
            frame.Dispose();
        }
    }

    private void QueueLatestPreviewFrame(DecodedVideoFrame frame)
    {
        var superseded = Interlocked.Exchange(ref _latestDecodedFrame, frame);
        if (superseded is null) return;
        Interlocked.Increment(ref _supersededPreviewFrames);
        superseded.Dispose();
    }

    private void CompositionTarget_Rendering(object? sender, EventArgs e)
    {
        var frame = Interlocked.Exchange(ref _latestDecodedFrame, null);
        if (frame is not null) RenderFrame(frame);
    }

    private void ShowPreviewStats(object? sender, EventArgs e)
    {
        var metrics = _videoPipeline?.Metrics;
        if (metrics is null) return;
        var presented = Interlocked.Read(ref _presentedFrames);
        var superseded = Interlocked.Read(ref _supersededPreviewFrames);
        var decodedFps = metrics.DecodedFrames - _previousDecodedFrames;
        var presentedFps = presented - _previousPresentedFrames;
        var supersededFps = superseded - _previousSupersededFrames;
        _previousDecodedFrames = metrics.DecodedFrames;
        _previousPresentedFrames = presented;
        _previousSupersededFrames = superseded;
        FrameText.Text =
            $"decode {decodedFps} FPS · ekran {presentedFps} FPS · UI birleştirilen {supersededFps}/sn · decoder kaybı {metrics.DecoderQueueDrops:N0}";
        if (_audioPipeline?.Metrics is { } audioMetrics)
        {
            AudioStatusText.Text =
                $"Telefon mikrofonu · seviye %{audioMetrics.PeakPercent} · OBS Opus · alınan {audioMetrics.ReceivedFrames:N0} · ses kuyruk kaybı {audioMetrics.QueueDrops:N0}";
        }
    }

    private void ShowTelemetry(DeviceTelemetry telemetry)
    {
        var battery = telemetry.BatteryPercent is null ? "bilinmiyor" : $"%{telemetry.BatteryPercent}";
        var headroom = telemetry.ThermalHeadroom is null ? "yok" : telemetry.ThermalHeadroom.Value.ToString("0.00");
        TelemetryText.Text =
            $"Batarya: {battery}{(telemetry.Charging ? " · şarj oluyor" : string.Empty)}\n" +
            $"Termal: {telemetry.ThermalStatus} · headroom {headroom}\n" +
            $"Encode: {telemetry.EncodedFrames:N0} · düşen: {telemetry.DroppedFrames:N0}";
    }

    private void ShowNewPairingOffer()
    {
        if (_server is null) return;
        var offer = PairingAddressBox.SelectedItem is PairingNetworkCandidate candidate
            ? _server.CreatePairingOffer(candidate.Address)
            : _server.CreatePairingOffer();
        PairingQrImage.Source = CreateQrImage(offer.ToUri());
        var link = PairingAddressBox.SelectedItem is PairingNetworkCandidate selected
            ? selected.DisplayName
            : "Otomatik adres";
        PairingText.Text = $"{link}\nSunucu: {offer.Host}:{offer.Port}\nSüre sonu: {offer.ExpiresAt.ToLocalTime():HH:mm:ss}";
    }

    private void RefreshPairingAddresses()
    {
        _refreshingPairingAddresses = true;
        try
        {
            var previousAddress = (PairingAddressBox.SelectedItem as PairingNetworkCandidate)?.Address;
            var candidates = PairingNetworkInterfaces.EnumerateIpv4();
            PairingAddressBox.ItemsSource = candidates;
            PairingAddressBox.SelectedItem = candidates.FirstOrDefault(candidate => candidate.Address == previousAddress)
                ?? candidates.FirstOrDefault();
        }
        finally
        {
            _refreshingPairingAddresses = false;
        }
    }

    private static BitmapImage CreateQrImage(string value)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(value, QRCodeGenerator.ECCLevel.Q);
        using var qr = new PngByteQRCode(data);
        using var stream = new MemoryStream(qr.GetGraphic(8));
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = stream;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }

    private void NewPairingCode_Click(object sender, RoutedEventArgs e) => ShowNewPairingOffer();

    private void RefreshPairingAddresses_Click(object sender, RoutedEventArgs e)
    {
        RefreshPairingAddresses();
        ShowNewPairingOffer();
    }

    private void PairingAddressBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (!_refreshingPairingAddresses && _server is not null) ShowNewPairingOffer();
    }

    private async void SwitchCamera_Click(object sender, RoutedEventArgs e) =>
        await SendControlAsync(new ControlMessage(PhoneCamProtocol.Version, "switch_camera"));

    private async void RequestKeyframe_Click(object sender, RoutedEventArgs e) =>
        await SendControlAsync(new ControlMessage(PhoneCamProtocol.Version, "request_keyframe"));

    private async void StopStream_Click(object sender, RoutedEventArgs e) =>
        await SendControlAsync(new ControlMessage(PhoneCamProtocol.Version, "stop"));

    private async void RotateClockwise_Click(object sender, RoutedEventArgs e)
    {
        _rotationDegrees = (_rotationDegrees + 90) % 360;
        await ReconfigureTransformAsync();
    }

    private async void ResetRotation_Click(object sender, RoutedEventArgs e)
    {
        _rotationDegrees = 0;
        await ReconfigureTransformAsync();
    }

    private async void ToggleMirror_Click(object sender, RoutedEventArgs e)
    {
        _mirrorHorizontal = !_mirrorHorizontal;
        MirrorButton.Content = _mirrorHorizontal ? "Aynayı kapat" : "Yatay ayna";
        await ReconfigureTransformAsync();
    }

    private async void ToggleTorch_Click(object sender, RoutedEventArgs e)
    {
        _torchEnabled = !_torchEnabled;
        TorchButton.Content = _torchEnabled ? "Flaşı kapat" : "Flaşı aç";
        await SendControlAsync(new ControlMessage(
            PhoneCamProtocol.Version,
            "set_torch",
            TorchEnabled: _torchEnabled));
    }

    private async void ToggleMicrophone_Click(object sender, RoutedEventArgs e)
    {
        _microphoneEnabled = !_microphoneEnabled;
        MicrophoneButton.Content = _microphoneEnabled ? "Mikrofonu kapat" : "Mikrofonu aç";
        await SendControlAsync(new ControlMessage(
            PhoneCamProtocol.Version,
            "set_microphone",
            MicrophoneEnabled: _microphoneEnabled));
    }

    private async Task ReconfigureTransformAsync()
    {
        if (_lastVideoConfig is null)
        {
            StatusText.Text = "Döndürmek için önce video akışını başlatın.";
            return;
        }
        await ConfigureVideoAsync(_lastVideoConfig);
        await SendControlAsync(new ControlMessage(PhoneCamProtocol.Version, "request_keyframe"));
    }

    private async Task SendControlAsync(ControlMessage message)
    {
        try
        {
            if (_server is null) throw new InvalidOperationException("Alıcı hazır değil.");
            await _server.SendControlAsync(message, _lifetime.Token);
        }
        catch (Exception exception) { StatusText.Text = FriendlyError(exception); }
    }

    private async Task RequestDecoderRecoveryAsync(string reason)
    {
        OnUi(() => StatusText.Text = reason);
        await SendControlAsync(new ControlMessage(PhoneCamProtocol.Version, "request_keyframe"));
    }

    private void OnUi(Action action) => Dispatcher.BeginInvoke(action);
    private void OnUiAsync(Func<Task> action) => Dispatcher.BeginInvoke(action);

    private static string FriendlyError(Exception exception) => exception switch
    {
        FileNotFoundException => exception.Message,
        UnauthorizedAccessException => "Güvenli yerel depoya erişilemedi.",
        IOException => "Bağlantı veya medya hattı kapandı.",
        _ => exception.Message,
    };

    protected override void OnClosing(CancelEventArgs e)
    {
        _lifetime.Cancel();
        base.OnClosing(e);
    }

    protected override async void OnClosed(EventArgs e)
    {
        CompositionTarget.Rendering -= CompositionTarget_Rendering;
        _previewStatsTimer.Stop();
        Interlocked.Exchange(ref _latestDecodedFrame, null)?.Dispose();
        if (_videoPipeline is not null) await _videoPipeline.DisposeAsync();
        if (_audioPipeline is not null) await _audioPipeline.DisposeAsync();
        if (_webRtcTransport is not null) await _webRtcTransport.DisposeAsync();
        if (_server is not null) await _server.DisposeAsync();
        _lifetime.Dispose();
        base.OnClosed(e);
    }
}
