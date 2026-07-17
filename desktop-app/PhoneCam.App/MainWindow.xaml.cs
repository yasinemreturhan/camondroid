using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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
    private PhoneCamServer? _server;
    private FfmpegVideoPipeline? _videoPipeline;
    private WriteableBitmap? _previewBitmap;
    private VideoConfig? _lastVideoConfig;
    private int _rotationDegrees;
    private bool _torchEnabled;
    private long _lastRenderedSequence;

    public MainWindow()
    {
        InitializeComponent();
        ObsUrlText.Text = ObsIntegration.MediaSourceUrl;
        ObsStatusText.Text = ObsIntegration.IsObsRunning() ? "OBS çalışıyor" : "OBS çalışmıyor";
        Loaded += Window_Loaded;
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
            });
            _server.VideoConfigured += config => OnUiAsync(() => ConfigureVideoAsync(config));
            _server.VideoNalReceived += frame => _videoPipeline?.TryWrite(
                frame.Payload,
                (frame.Flags & ProtocolFrameFlags.KeyFrame) != 0);
            _server.TelemetryReceived += telemetry => OnUi(() => ShowTelemetry(telemetry));
            _server.RemoteError += error => OnUi(() =>
            {
                if (error.Code == "TORCH_UNAVAILABLE")
                {
                    _torchEnabled = false;
                    TorchButton.Content = "Flaşı aç";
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

    private async Task ConfigureVideoAsync(VideoConfig config)
    {
        _lastVideoConfig = config;
        if (_videoPipeline is not null) await _videoPipeline.DisposeAsync();
        try
        {
            _videoPipeline = new FfmpegVideoPipeline(config, new VideoTransform(_rotationDegrees));
            _previewBitmap = new WriteableBitmap(
                _videoPipeline.OutputWidth,
                _videoPipeline.OutputHeight,
                96,
                96,
                PixelFormats.Bgra32,
                null);
            PreviewImage.Source = _previewBitmap;
            _videoPipeline.FrameDecoded += frame => OnUi(() => RenderFrame(frame));
            _videoPipeline.PipelineError += exception => OnUi(() => StatusText.Text = $"Video hatası: {exception.Message}");
            _videoPipeline.PipelineWarning += warning => OnUi(() => ObsStatusText.Text = warning);
            _videoPipeline.RecoveryRequested += reason => _ = RequestDecoderRecoveryAsync(reason);
            VideoText.Text = $"{config.Width}×{config.Height} · {config.Fps} FPS\nH.264 · {config.BitrateKbps:N0} kbps · dönüş {_rotationDegrees}°";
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
        if (_previewBitmap is null || frame.Width != _previewBitmap.PixelWidth || frame.Height != _previewBitmap.PixelHeight) return;
        _previewBitmap.WritePixels(
            new Int32Rect(0, 0, frame.Width, frame.Height),
            frame.Bgra,
            checked(frame.Width * 4),
            0);
        _lastRenderedSequence = frame.Sequence;
        var metrics = _videoPipeline?.Metrics;
        FrameText.Text = metrics is null
            ? $"{_lastRenderedSequence:N0} kare"
            : $"{_lastRenderedSequence:N0} kare · decoder kuyruk kaybı {metrics.DecoderQueueDrops:N0}";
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
        var offer = _server.CreatePairingOffer();
        PairingQrImage.Source = CreateQrImage(offer.ToUri());
        PairingText.Text = $"Sunucu: {offer.Host}:{offer.Port}\nSüre sonu: {offer.ExpiresAt.ToLocalTime():HH:mm:ss}";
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

    private async void ToggleTorch_Click(object sender, RoutedEventArgs e)
    {
        _torchEnabled = !_torchEnabled;
        TorchButton.Content = _torchEnabled ? "Flaşı kapat" : "Flaşı aç";
        await SendControlAsync(new ControlMessage(
            PhoneCamProtocol.Version,
            "set_torch",
            TorchEnabled: _torchEnabled));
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
        if (_videoPipeline is not null) await _videoPipeline.DisposeAsync();
        if (_server is not null) await _server.DisposeAsync();
        _lifetime.Dispose();
        base.OnClosed(e);
    }
}
