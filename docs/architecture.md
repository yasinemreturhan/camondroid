# Mimari

## Mevcut MVP veri akışı

```text
Android Camera2 -> MediaCodec H.264 Surface -> PCP1 binary frame -> pinned TLS
      ^                                                        |
      | control: switch/keyframe/bitrate/stop                  v
Thermal policy <- telemetry JSON <- TLS <- .NET receiver -> FFmpeg decoder -> WPF/Avalonia
                                                        +-> localhost relay -> native OBS source
```

Kontrol, telemetri ve medya ayrı frame tipleridir; MVP'de aynı şifreli TCP
bağlantısında multiplex edilir. Bu seçim çalışan, küçük ve test edilebilir ilk
teslimatı sağlar; TCP head-of-line ve yerleşik congestion/jitter yönetimi olmaması
nedeniyle transport `PhoneCam.Network` sınırında değiştirilebilir tutulur.
WebRTC adapter'ı sonraki performans kapısıdır.

## Modül sınırları

```text
android-app/
  app/                         Activity ve composition root
  core/common/                 kamera modelleri, profil ve saf thermal policy
  core/media/                  Camera2 keşif/preview/stream + MediaCodec
  core/network/                PCP1 framing ve pinned TLS client
  core/security/               Keystore korumalı pairing kaydı
  core/telemetry/              PowerManager/BatteryManager adapter'ı
  feature/camera/              Compose UI ve ViewModel
  service/camera-foreground-service/  yayın oturumu sahibi

desktop-app/
  PhoneCam.App/                WPF composition root ve preview
  PhoneCam.Linux/              Avalonia Linux composition root ve preview
  PhoneCam.Core/               wire modelleri, framing, backoff
  PhoneCam.Network/            TLS receiver, pairing/auth ve stream dispatch
  PhoneCam.Media/              FFmpeg decode + OBS UDP relay
  PhoneCam.Security/           sertifika, DPAPI/Unix izinli pairing kaydı
  PhoneCam.Obs/                bağımsız geçici OBS yolunun bilgisi
  PhoneCam.VirtualCamera/      Faz 6 tasarım sınırı; implementasyon değil
  PhoneCam.Tests/              protocol/security/TLS integration testleri

obs-plugin/phonecam-pro/       libobs native composite source
```

## Android kaynak sahipliği

Activity yalnız kullanıcı eylemiyle foreground service'i başlatır. Yayın sırasında
kamera, encoder, socket, bounded frame kuyruğu ve partial wake lock servisin tek
sahipliğindedir. Local preview önce kapatılır. Kamera değişiminde socket kapatılır,
önceki coroutine/session'ın bitmesi beklenir ve yeni Camera2 session aynı encoder
pipeline kuralıyla açılır. Kullanıcı stop ve termal safety stop yeniden bağlanmayı
kilitler; diğer bağlantı hataları 1/2/5/10/30 saniye backoff uygular.

MediaCodec girişi `COLOR_FormatSurface`'tır; CPU YUV kopyası yoktur. Encoder
donanım desteği size/rate ile seçilir, CBR ve iki saniyelik GOP kullanılır,
keyframe/bitrate runtime komutları desteklenir. Streaming sırasında Android
preview fan-out henüz yoktur; UI service durumunu gösterir.

## Termal bağlantı

`ThermalPolicy` saf domain kararıdır. Service listener çıktısını bitrate'e ve
varsa capability-doğrulanmış düşük çözünürlük fallback'ine uygular. Critical
durum 30 saniye sürerse kontrollü stop olur; durum düzelirse sayaç iptal edilir.
Emergency/Shutdown anlık ve kullanıcı yeniden başlatmalı stop'tur. Celsius
üretilmez.

## Windows kaynak sahipliği

`PhoneCamServer` yalnız eşleşmiş token hash'i doğrulanan bir telefonu aktif
oturuma alır. WPF/Avalonia network callback'inde decode yapmaz; bounded media
kuyruğu FFmpeg process adapter'ına aktarır. Decoder BGRA kareleri masaüstü
preview'una, ikinci FFmpeg process'i aynı Annex-B stream'i localhost relay'e
verir. Native OBS eklentisi bu iki loopback akışını tek source altında birleştirir.
FFmpeg yoksa açık hata üretilir.

Gerçek sanal kamera ayrı native modül olacaktır. Ağ receiver'ın içine COM/Media
Foundation kaydı gömülmez; hedef `MFCreateVirtualCamera` + C++/WinRT media source,
NV12 frame hub ve placeholder üretimidir.

## Güvenlik sınırı

QR host/port, self-signed desktop sertifika SHA-256 izi, nonce, 256-bit tek
kullanımlık secret ve expiry taşır. Telefon TLS sertifikasını bu izle sabitler.
Desktop secret/nonce'u yalnız bir kez tüketip 256-bit cihaz token'ı verir.
Android token'ı Keystore AES/GCM ile korur. Windows yalnız SHA-256 token hash'ini
DPAPI CurrentUser ile korur. Linux private key ve token-hash kaydını kullanıcıya
özel `0600` dosyalarda saklar. Ağdaki medya ve kontrol TLS 1.2/1.3 dışına çıkmaz;
OBS geçişi yalnız loopback'tir.

## Gelecek adapter kapıları

- `PhoneCam.Network`: PCP1/TCP yerine WebRTC RTP/DataChannel
- `PhoneCam.Media`: FFmpeg yerine native Media Foundation/D3D11 decoder
- `PhoneCam.VirtualCamera`: C++/WinRT `MFCreateVirtualCamera`
- USB tethering: aynı auth/framing'in farklı route üzerinden kullanımı
- `DeviceRegistry`/`DeviceSession`: tek bağlantıdan izole çoklu telefon actor'larına geçiş
- `MediaHub`/`OutputSlot`: OBS ve sanal kamera için cihazdan bağımsız fan-out

Üretim transport ve multi-camera hedef modeli için
[transport-evolution.md](transport-evolution.md) ve [multi-camera.md](multi-camera.md)
karar kayıtları bağlayıcıdır.

Bu kapılar interface sınırıdır; mevcut depoda var olmayan capability sayılmaz.
