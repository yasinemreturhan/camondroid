# Teknik keşif

Tarih: 2026-07-17. Bu belge Faz 1 karar kaydıdır; uygulama öncesi platform
sınırlarını ve seçilmeyen alternatifleri görünür kılar.

## Karar özeti

| Alan | Seçim | Temel neden |
|---|---|---|
| Android kamera | Camera2; CameraX yalnız uyumluluk adaptörü | Fiziksel/mantıksal kamera, manuel kontrol ve gerçek capability metadata |
| Android video | Camera2 → MediaCodec H.264 input Surface | MVP'de CPU frame kopyasını kaldırır; preview yayın sırasında kapanır |
| MVP yerel medya | PCP1 framed Annex-B H.264 + certificate-pinned TLS/TCP | İki platformda küçük, denetlenebilir ve build edilebilir ilk dikey dilim |
| Üretim transport adayı | WebRTC RTP/DataChannel adapter'ı | Kayıplı ağda congestion, jitter, NACK/PLI ve ses senkronu |
| Keşif | İlk MVP QR endpoint; sonraki Android NSD + Windows DNS-SD/mDNS | QR çalışır; discovery implement edilmeden capability sayılmaz |
| Eşleştirme | Süreli tek-kullanımlık QR secret + desktop sertifika izi + cihaz token'ı | Replay/MITM azaltma; özel kripto primitive yazmadan TLS kullanımı |
| Android durum | Açık state machine + Flow | Kaynak kapanışı, cancellation ve recovery davranışını test etmek |
| Windows UI | .NET 8 WPF + MVVM | Olgun masaüstü yaşam döngüsü ve modüler native interop |
| Windows MVP medya | FFmpeg process adapter + WPF BGRA preview + localhost MPEG-TS | Linux'ta cross-build edilebilir dikey dilim; FFmpeg açık runtime dependency |
| Sanal kamera | Windows 11 `MFCreateVirtualCamera`, current-user system lifetime | Kernel driver olmadan sistemce enumerate edilen resmi yol |
| USB üretim | Önce USB tethering/RNDIS üzerinde aynı güvenli IP protokolü; AOA spike | Aynı transport ve güvenlik katmanını yeniden kullanır, driver yükünü azaltır |
| Üretim medya standardı | Pinned native WebRTC; mevcut TLS yalnız pairing/signaling ve fallback | Wi-Fi freeze, congestion, NACK/PLI, A/V sync ve iOS ortaklığı |
| iOS | AVFoundation + VideoToolbox/WebRTC; foreground-only kamera | Public API sınırlarına uygun ortak receiver protokolü |
| Çoklu kamera | Önce çoklu telefon/session; sonra capability-gated concurrent lens | Arıza izolasyonu ve OBS/virtual-camera slot modeli |

## Camera2 ve fiziksel lensler

Camera2, `CameraManager.cameraIdList` ile ayrı açılabilen kameraları verir.
Android 9/API 28 ile logical multi-camera capability ve
`physicalCameraIds` geldi. Fiziksel ID'nin logical metadata altında görünmesi,
onun bağımsız `openCamera` ile açılacağını garanti etmez. Her doğrudan ID izin
sonrası kısa bir open/close probe ile doğrulanır; child ID ayrı açılamıyorsa
"üretici tarafından ayrı kamera olarak sunulmuyor" durumu gösterilir.

Lens sınıflandırması facing, focal length ve physical sensor size ile hesaplanan
yatay görüş açısına dayanır. `Ultra Geniş`, `Ana` ve `Telefoto` etiketleri tahmin
bayrağı taşır. Macro yalnız metadata ile güvenilir belirlenemediği için kesin
etiket üretilmez. Depth capability ayrıca raporlanır.

`SCALER_STREAM_CONFIGURATION_MAP`, Surface hedef boyutları ve minimum frame
duration için yetkili kaynaktır. Kamera çözünürlüğü, seçilen hardware encoder'ın
`VideoCapabilities` size/rate desteğiyle kesiştirilmeden yayın profili olarak
sunulmaz. High-speed listeleri normal capture session'da kullanılmaz.

Kaynaklar: [Camera2 multi-camera](https://developer.android.com/media/camera/camera2/multi-camera),
[CameraCharacteristics](https://developer.android.com/reference/android/hardware/camera2/CameraCharacteristics),
[StreamConfigurationMap](https://developer.android.com/reference/android/hardware/camera2/params/StreamConfigurationMap).

## MediaCodec düşük gecikme

H.264 zorunlu, HEVC capability varsa opsiyonel, AV1 yalnız hardware encoder ve
ölçüm doğrulanırsa deneysel olacaktır. Encoder `COLOR_FormatSurface` kullanır;
Camera2 görüntüsü EGL üzerinden encoder input Surface'e taşınır. Runtime codec
seçimi `MediaCodecList` ve `isFormatSupported` ile yapılır. Küçük GOP,
`KEY_PRIORITY`, bitrate değişimi ve sync-frame request standart anahtarlardır.
Vendor low-latency parametreleri yalnız allowlist + cihaz testiyle etkinleştirilir.

Önemli düzeltme: `CodecCapabilities.FEATURE_LowLatency` resmi API'de **decoder
only** olarak tanımlıdır; encoder desteği gibi yorumlanamaz. B-frame kapatma da
her encoder'da standart biçimde garanti değildir. Gerçek output formatı ve frame
reordering ölçülür, karşılamayan encoder için profil reddedilir veya gecikme
uyarısı verilir.

Kaynaklar: [MediaCodec](https://developer.android.com/reference/android/media/MediaCodec),
[CodecCapabilities](https://developer.android.com/reference/android/media/MediaCodecInfo.CodecCapabilities).

## Foreground camera service ve ekran kapalı kullanım

Android 11+ camera/microphone foreground service type ister. Android 12+
background FGS başlatmayı, Android 14+ ise while-in-use camera/microphone iznini
servis yaratılırken daha sıkı denetler. Bu nedenle servis yalnız görünür Activity
üzerindeki kullanıcı `Başlat` eyleminden sonra başlatılır; önce izinler
doğrulanır, servis hemen bildirime yükseltilir. Boot receiver, gizli yeniden
başlatma veya kamera gizlilik göstergesini bastırma yoktur.

Başarıyla görünür durumdan başlatılmış camera-type FGS, Activity arka plana
gittikten ve ekran kapandıktan sonra kamerayı sürdürebilir; yine de OEM power
manager bunu sonlandırabilir. Minimal `PARTIAL_WAKE_LOCK` yalnız aktif session
boyunca, referans sayımı kapalı ve `finally` ile bırakılır. Bildirim stop/mute/
switch PendingIntent'leri idempotent komutlardır. Kullanıcı durdurduysa recovery
yapılmaz.

Kaynaklar: [FGS service types](https://developer.android.com/develop/background-work/services/fgs/service-types),
[background start restrictions](https://developer.android.com/develop/background-work/services/fgs/restrictions-bg-start),
[Android 11 FGS privacy changes](https://developer.android.com/about/versions/11/privacy/foreground-services).

## Thermal ve güç API planı

API 29+ `addThermalStatusListener` temel sinyaldir. API 30+
`getThermalHeadroom(0)` en fazla on saniyede bir çağrılır; NaN veya unsupported
normal bir capability sonucudur. API 36+ listener kullanılabilir ancak minSdk 29
için polling fallback korunur. Değerler OEM'e göre farklı eşleştiğinden status ve
headroom ayrı raporlanır. Celsius tahmini yapılmaz.

BatteryManager sticky broadcast; charging, yüzde ve low-battery bilgisini,
PowerManager ise power-save durumunu sağlar. Termal karar state machine'i
hysteresis/cooldown kullanır; Critical sonrası otomatik yükseltme hemen yapılmaz,
Emergency/Shutdown kullanıcı yeniden başlatana kadar kilitlidir.

Kaynaklar: [PowerManager thermal API](https://developer.android.com/reference/android/os/PowerManager),
[Thermal API guidance](https://developer.android.com/games/optimize/adpf/thermal).

## MVP transport ve WebRTC geçişi

İlk çalışan dikey dilimde Android MediaCodec Annex-B H.264, versioned PCP1 binary
frame içinde sertifika-sabitlenmiş TLS/TCP ile .NET receiver'a gider. Kontrol ve
telemetri ayrı frame type'larıdır ancak aynı stream'i paylaşır. Bu yol A/V sync,
jitter buffer ve congestion controller sağlamaz; ses bu nedenle dahil değildir.

WebRTC native; H.264/Opus, DTLS-SRTP, jitter buffer, congestion control, NACK,
PLI/keyframe ve DataChannel sağlar ve kayıplı Wi-Fi için üretim adayı kalır.
`libwebrtc` native API churn/binary riski ve Windows/.NET binding doğrulanmadan
MVP'ye rastgele gömülmemiştir. Transport adapter sınırı bu geçiş için korunur.

Kaynak: [WebRTC projesi](https://webrtc.org/).

## Windows sanal kamera doğrulaması

`MFCreateVirtualCamera` minimum Windows build 22000'de software camera source
oluşturur. Current-user kayıt admin gerektirmez; all-users admin ister. Kaynak,
CLSID ile aktive edilen out-of-process güven sınırı gözeten custom Media Source
olur. İlk format NV12'tir; BGRA preview'dan GPU video processor ile dönüşür.
Birden çok consumer için tek üretici frame ring buffer ve bağımsız sample clock
kullanılır; tüketici network decoder'ın sahibi olmaz.

.NET UI doğrudan Media Foundation'ı yönetmez: Microsoft yönetilen API sunmaz.
Native `PhoneCam.VirtualCamera.Native` C++/WinRT DLL/COM server; C ABI üzerinden
.NET host ile durum paylaşır. Windows 10 için modern API yoktur. Signed UMDF
custom media source/driver veya OBS-only fallback ayrı ürün kararıdır; kernel
driver MVP'ye gizlice eklenmez.

Kaynaklar: [MFCreateVirtualCamera](https://learn.microsoft.com/en-us/windows/win32/api/mfvirtualcamera/nf-mfvirtualcamera-mfcreatevirtualcamera),
[Media Foundation SDK](https://learn.microsoft.com/en-us/windows/win32/medfound/about-the-media-foundation-sdk),
[Microsoft SimpleMediaSource sample](https://learn.microsoft.com/en-us/samples/microsoft/windows-driver-samples/simplemediasource-sample/).

## USB seçenekleri

1. **ADB forward:** yalnız geliştirici spike/diagnostics; son kullanıcı ürünü değil.
2. **USB tethering/RNDIS/NCM:** üretim için ilk aday. Aynı mTLS/WebRTC stack'i
   link-local route üzerinde çalışır. Kullanıcı cihazında tethering UI/driver
   davranışı test edilmelidir.
3. **Android Open Accessory:** Windows host accessory olur; bulk endpoint iyi
   gecikme sunabilir fakat Windows tarafında accessory handshake/driver ve OEM
   desteği gerekir. Paralel teknik spike yapılır.
4. **Özel USB/WinUSB:** imzalı driver, kurulum ve destek maliyeti nedeniyle son
   seçenek.

AOA'da harici taraf USB host ve güç sağlayıcıdır; Android hardware desteği OEM'e
bağlıdır ve tek accessory desteklenir. Bu nedenle “driver gerektirmez” varsayımı
yapılamaz. Kaynak: [Android USB accessory overview](https://developer.android.com/develop/connectivity/usb/accessory).

## OBS entegrasyonu

Seviye 1, standart Video Capture Device olarak sanal kameradır ve OBS bağımsızdır.
Seviye 2, kullanıcı izniyle OBS WebSocket 5.x üzerinden source/scene yönetimidir;
OBS 28+ obs-websocket'i birlikte getirir. Özel native OBS plugin yalnız telemetri
paneli veya doğrudan frame yolu ölçülebilir fayda sağlarsa geliştirilir.

OBS plugin kodu OBS ile linklenirse GPL yükümlülüğü ayrı dağıtım modülü olarak
ele alınır. Kaynak: [obs-websocket resmi deposu](https://github.com/obsproject/obs-websocket).

## Lisans planı

| Bileşen | Beklenen lisans | Politika |
|---|---|---|
| AndroidX/Jetpack | Apache-2.0 | NOTICE üret |
| Kotlin/coroutines | Apache-2.0 | NOTICE üret |
| libwebrtc/libyuv (gelecek) | BSD-3-Clause | commit + notice sabitle |
| Opus | BSD-3-Clause | notice ekle |
| ZXing (QR) | Apache-2.0 | yalnız gerekli modül |
| .NET | MIT | runtime notices |
| OBS WebSocket protokolü | GPL-2.0 repo | protokol istemcisini bağımsız yaz; kod kopyalama yok |
| Özel OBS plugin | GPL uyumlu | ayrı paket ve kaynak yükümlülüğü |
| QRCoder | MIT | notice ekle |
| FFmpeg | LGPL/GPL build'e bağlı | binary depoda yok; seçilen build'i SBOM/lisans kapısından geçir |

SBOM ve otomatik license scan dağıtım kapısıdır. Proje ana lisansı ürün sahibi
seçmeden public release yapılmaz.

## Başlıca riskler

| Risk | Etki | Azaltma / kapı |
|---|---|---|
| OEM fiziksel lensi gizler | Lens seçilemez | Açık capability + kullanıcı açıklaması; private API yok |
| Camera+encoder boyut/FPS kesişmez | Session configure hatası | Tam kesişim ve gerçek configure smoke test |
| Encoder frame reorder/vendor davranışı | Gecikme artar | Cihaz profili, ölçüm, H.264 baseline fallback |
| FGS OEM tarafından öldürülür | Ekran kapalı akış kesilir | OEM yardım ekranı, görünür recovery, matriste uzun test |
| WebRTC native API churn | Build/upgrade maliyeti | Adapter ve sabit commit, reproducible build |
| Windows 10 virtual camera | Sistem webcam yok | Windows 11 MVP tabanı; signed driver ayrı karar |
| Multi-client sample starvation | Zoom/Teams çatışması | Fan-out buffer ve consumer test harness |
| Şarj + encode ısısı | Donanım koruması | Zorunlu thermal policy, charging cap, cooldown |
| mDNS ağ izolasyonu | Keşif yok | Manuel IP/QR endpoint fallback, anlaşılır hata |
| Lisans/codec patentleri | Dağıtım riski | Hukuki inceleme, OS hardware codecs, SBOM |

## Faz 1 ayrıntılı görev listesi

- [x] Gereksinimleri MVP / sonraki faz olarak ayır.
- [x] Camera2 logical/physical erişim ve capability sorgusunu doğrula.
- [x] MediaCodec Surface ve low-latency semantiğini doğrula.
- [x] Android 11–15+ foreground camera service kurallarını doğrula.
- [x] Thermal status/headroom örnekleme sınırını belirle.
- [x] WebRTC ile custom RTP alternatifini karşılaştır.
- [x] Windows modern virtual camera minimum build ve native sınırını doğrula.
- [x] USB seçeneklerini kullanıcı/driver maliyetiyle karşılaştır.
- [x] OBS entegrasyon seviyelerini ve lisans ayrımını belirle.
- [x] Güvenlik trust bootstrap ve yerel ağ sınırını tasarla.
- [x] Monorepo modül sınırlarını belirle.
- [ ] İki Samsung, bir Pixel ve bir Xiaomi cihazda capability dump topla.
- [ ] Windows 11 23H2/24H2 üzerinde `MFCreateVirtualCamera` spike yap.
- [ ] Seçilecek libwebrtc commit için Android/Windows reproducible build spike yap.
- [ ] USB tethering ve AOA için aynı cihazlarda gecikme/ısı ölçümü yap.
- [ ] Ürün lisansını ve codec patent dağıtım politikasını hukukla onayla.

## 2026-07-18 genişleme kararı

USB/IP ilk dikey dilimi, iOS uygulanabilirliği ve çoklu kamera sınırları yeniden
doğrulandı. Ayrıntılar:

- [Medya transport evrimi](transport-evolution.md)
- [iOS uygulanabilirlik planı](ios-feasibility.md)
- [Çoklu kamera mimarisi](multi-camera.md)
- [USB transport](usb-transport.md)

Son beş madde fiziksel cihaz/Windows build ve ürün sahibi kararı gerektiren Faz 1
çıkış kapılarıdır; kodla varmış gibi işaretlenmez.
