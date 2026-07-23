# Windows sanal kamera (Faz 6) — tasarım

## Amaç

PhoneCam'i Windows 11'de Zoom/Teams/Discord/OBS gibi herhangi bir uygulamanın
kamera listesinde gerçek bir sistem kamerası olarak göstermek. Bugünkü OBS-only
localhost UDP Media Source yolu değişmez; bu, ondan bağımsız ek bir çıkış yoludur.

## Ortam kısıtı (bu speci şekillendiren en önemli gerçek)

Bu tasarım ve sonraki implementasyon Linux/WSL2 ortamında, Windows derleyicisi
(MSVC/Windows SDK) olmadan yazılıyor. Yazılan C++/native kod bu ortamda
derlenemez, çalıştırılamaz, register olup olmadığı test edilemez. Kullanıcı
Windows 11 makinesinde build edip test edecek ve hataları geri bildirecek.
Tasarım bu yüzden:
- Native yüzeyi mümkün olduğunca küçük tutar; test edilebilir mantık C#'a taşınır.
- En belirsiz/riskli adımı (COM registration/activation) en ucuz şekilde en
  başta doğrulayacak bir build sırası önerir (bkz. "Doğrulama kilometre taşları").
- Doğrulanmamış varsayımları açıkça işaretler (bkz. "Riskler").

## Kapsam

### v1 içinde

- Session lifetime, CurrentUser access, `MFVirtualCameraType_SoftwareCameraSource`.
- Tek NV12 CPU buffer yolu (D3D11 zero-copy yok).
- 5 placeholder durumu: telefon bekleniyor, bağlantı kesildi, kamera
  değiştiriliyor, telefon aşırı ısındı, izin gerekli — düz renk + sabit basit
  ikon (dinamik metin render'ı yok).
- Tek `FrameHub`, çoklu consumer (birden fazla uygulama aynı anda kamerayı
  açabilir), yavaş consumer drop edilir.
- Windows Build 22000+ kontrolü; altındaysa özellik sessizce gizlenir, geri
  kalan uygulama (OBS yolu dahil) etkilenmez.

### v1 dışında (bilinçli olarak ertelendi)

- System lifetime (PhoneCam.App kapalıyken de kamera listede kalması).
- D3D11 texture zero-copy paylaşımı.
- Windows 10 için imzalı UMDF driver yolu.
- Dinamik metin/font render'ı (placeholder'larda).
- Aynı anda birden fazla telefon/kamera kaynağı.

## Mimari

```
PhoneCam.VirtualCamera/                (yönetilen, .NET 8, PhoneCam.App referans verir)
  Abstractions/
    IVirtualCameraFrameSink.cs         — PhoneCam.App'in çağıracağı arayüz
    VirtualCameraState.cs             — Idle/Registering/Running/Stopped/Failed + placeholder enum'ı
  FrameConverter/
    Bgra8888ToNv12Converter.cs        — saf, yan etkisiz dönüşüm; birim test edilir
  Native/
    NativeVirtualCameraInterop.cs     — P/Invoke bildirimleri (DllImport "PhoneCam.VirtualCamera.Native.dll")
    INativeVirtualCamera.cs           — interop'un arkasındaki arayüz (test'te sahteleniyor)
  VirtualCameraController.cs          — lifecycle state machine, hata eşleme, orkestrasyon
  Diagnostics/
    VirtualCameraErrorMapper.cs       — HRESULT/hata kodu → kullanıcı dostu mesaj

PhoneCam.VirtualCamera.Native/         (C++, Win32 DLL, WRL/ComPtr — tam WinRT projeksiyonu değil)
  Guids.h                             — sabit CLSID (kaynak) ve arayüz GUID'leri
  ClassFactory.{h,cpp}                — CLSID için COM class factory
  MediaSource.{h,cpp}                 — IMFMediaSource implementasyonu
  MediaStream.{h,cpp}                 — IMFMediaStream implementasyonu
  StreamDescriptor.{h,cpp}            — format negotiation (IMFMediaTypeHandler vb.)
  FrameHub.{h,cpp}                    — son kareyi ref-counted tutan, çoklu consumer'a dağıtan yapı
  PlaceholderFrames.{h,cpp}           — 5 durumun düz renk+ikon NV12 buffer'ları (derleme zamanı üretilir)
  Registration.{h,cpp}                — MFCreateVirtualCamera + Start/Stop/Shutdown sarmalayıcı
  Interop.cpp                        — dışa açılan C ABI (extern "C", __declspec(dllexport))
  CMakeLists.txt / PhoneCam.VirtualCamera.Native.vcxproj
```

Dışa açılan C ABI (managed'ın P/Invoke edeceği tam yüzey, kasıtlı olarak küçük):

```c
HRESULT PhoneCamVCam_Create(const wchar_t* friendlyName, void** handleOut);
HRESULT PhoneCamVCam_Start(void* handle);
HRESULT PhoneCamVCam_Stop(void* handle);
HRESULT PhoneCamVCam_Shutdown(void* handle);
HRESULT PhoneCamVCam_PushFrame(void* handle, const uint8_t* nv12, uint32_t width, uint32_t height, uint32_t stride, int64_t timestampUs);
HRESULT PhoneCamVCam_SetPlaceholderState(void* handle, int placeholderState);
HRESULT PhoneCamVCam_GetLastErrorMessage(void* handle, wchar_t* buffer, uint32_t bufferChars);
```

Native tarafın seçim gerekçesi: `PhoneCam.App:MainWindow.xaml.cs` yalnız bu 7
fonksiyonu çağırır; COM/Media Foundation detayları WPF host'a hiç sızmaz
(`docs/architecture.md`'nin "Ağ receiver'ın içine COM/Media Foundation kaydı
gömülmez" kararıyla tutarlı).

## Kare akışı

1. `FfmpegVideoPipeline` bugünkü gibi BGRA decode eder (değişmiyor).
2. `MainWindow`'un bugünkü `VideoNalReceived`/preview besleme noktasına, aynı
   decoded frame'i `VirtualCameraController.PushFrame(bgra, width, height)`'e de
   ileten tek satırlık bir tap eklenir.
3. `VirtualCameraController` içeride `Bgra8888ToNv12Converter.Convert(...)` çağırır
   (saf fonksiyon, managed heap'te NV12 byte buffer üretir).
4. `NativeVirtualCameraInterop.PushFrame(handle, nv12Bytes, ...)` P/Invoke ile
   native `FrameHub`'a yazılır (ref-counted swap; managed tarafta senkron/hızlı,
   native tarafta kilit süresi minimal).
5. Media Foundation frame server bir consumer'ın (Zoom/OBS/Teams) örnek
   isteğiyle native `MediaStream::RequestSample`'ı çağırdığında, **tamamen
   native tarafta**, `FrameHub`'dan son kareyi alıp `IMFSample` olarak
   teslim eder. Managed'a per-frame geri dönüş yoktur (gecikme/karmaşıklık
   riskini azaltmak için bilinçli tercih).

Preview yolu (WPF `TextureView`/bitmap) bu tap'ten etkilenmez, dokunulmuyor.

## Yaşam döngüsü ve registration

- `VirtualCameraController.EnsureStartedAsync()` uygulama açılışında (veya ilk
  yayın başladığında) **arka plan thread'inde** (`Task.Run`, asla UI/Dispatcher
  thread'i — resmi dokümanda deadlock uyarısı var) çağrılır.
- Sıra: `PhoneCamVCam_Create("PhoneCam", ...)` → native tarafta
  `MFCreateVirtualCamera(SoftwareCameraSource, Session, CurrentUser, L"PhoneCam",
  <sabit CLSID string>, nullptr, 0, &virtualCamera)` → `virtualCamera->Start(nullptr)`.
  Windows, verilen ada otomatik olarak " Windows Virtual Camera" ekler; bu yüzden
  yalnızca "PhoneCam" veriyoruz (çift isim olmasın).
- Windows build < 22000 ise `Create` çağrılmadan önce `RtlGetVersion`/
  `Environment.OSVersion` ile kontrol edilir; özellik sessizce devre dışı kalır,
  geri kalan uygulama (OBS yolu dahil) normal çalışır.
- Uygulama kapanışında `PhoneCamVCam_Shutdown` çağrılır (Session lifetime'da bu,
  kameranın enumerable olmaktan çıkması demektir — beklenen davranış).
- Idempotency: `Create`/`Start`/`Stop`/`Shutdown` tekrar çağrılabilir olmalı
  (uygulama yeniden bağlanma/hata kurtarma sırasında rastgele çağırabilir).

## Placeholder durumları

`VirtualCameraState` enum: `WaitingForPhone, Disconnected, SwitchingCamera,
Overheated, PermissionRequired`. `MainWindow`'daki mevcut bağlantı/thermal event
handler'ları (`PhoneConnected`/`PhoneDisconnected`/thermal telemetry) zaten var
olan yerlerine tek satır `_virtualCamera.SetState(...)` çağrısı eklenir.
Native taraf bu duruma karşılık gelen önceden üretilmiş düz renk+ikon NV12
buffer'ını `FrameHub`'a gerçek kare yerine sunar. Kişisel veri (telefon adı,
IP vb.) placeholder'a hiç yazılmaz.

## Hata yönetimi

- `E_ACCESSDENIED` → "Windows kamera gizlilik ayarı erişimi engelliyor, Ayarlar
  > Gizlilik > Kamera'yı kontrol edin."
- Registration genel hatası → banner + log; uygulama çalışmaya devam eder,
  sanal kamera özelliği o oturum için pasif kalır.
- `PushFrame` native tarafta hata dönerse (ör. handle geçersiz) yayın
  etkilenmez; sadece sanal kamera tarafı sessizce atlanır ve bir kerelik uyarı
  loglanır (spam yok).

## Test stratejisi

Bu ortamda çalıştırılabilenler (`dotnet test`, Linux'ta yeşil olması beklenir):
- `Bgra8888ToNv12Converter`: bilinen küçük BGRA girişler → beklenen NV12 byte'ları
  (birkaç sabit renk + tek pikselden büyük bir örnek, stride/padding dahil).
- `VirtualCameraController` lifecycle: `INativeVirtualCamera` sahte
  (fake/mock) implementasyonla — build<22000 durumunda Create çağrılmadığını,
  E_ACCESSDENIED'in doğru mesaja eşlendiğini, Start/Stop/Shutdown çağrı
  sırasını, state değişiminin doğru `SetPlaceholderState` çağrısını tetiklediğini
  doğrular.

Bu ortamda çalıştırılamayanlar (Windows 11'de kullanıcı doğrular):
- Native COM kodunun derlenmesi.
- Gerçek `MFCreateVirtualCamera` registration/activation.
- Kameranın Zoom/Teams/OBS/Discord'da görünmesi ve gerçek görüntü akıtması.

## Doğrulama kilometre taşları (build sırası)

Belirsizliği en pahalı yerde değil en ucuz yerde yakalamak için:

1. **Milestone 0 (en riskli varsayımı izole eder):** Sadece düz mavi renkli
   sabit bir NV12 kare üreten minimal `MediaSource`, gerçek `FrameHub`/placeholder/
   NV12 dönüşüm mantığı olmadan register edilir. Kullanıcı bunu build edip
   Windows Kamera uygulaması/OBS'te "PhoneCam Windows Virtual Camera" görünüyor
   mu, mavi kare akıyor mu diye tek başına doğrular. Burada çıkacak hatalar COM
   registration/activation hakkında — en değerli erken sinyal.
2. **Milestone 1:** Gerçek `FrameHub` + `PushFrame` P/Invoke + BGRA→NV12 +
   `MainWindow` entegrasyonu; canlı telefon görüntüsü akıyor mu.
3. **Milestone 2:** 5 placeholder durumu + hata eşleme + build<22000 gating.

Plan dokümanı bu üç milestone'u ayrı, birbirinden bağımsız doğrulanabilir
adımlar olarak yapılandıracak.

## Riskler ve doğrulanmamış varsayımlar (açıkça işaretli)

- **En büyük risk:** CLSID'li custom media source'un Session lifetime altında
  tam olarak nasıl aktive edildiği (in-process `CoRegisterClassObject` yeterli
  mi, yoksa `HKCU\...\CLSID\{...}\InprocServer32` registry girdisi de mi
  gerekiyor) resmi dokümanda ayrıntılı değil. Milestone 0 bunu izole ediyor.
- WRL (`Microsoft::WRL::RuntimeClass`/`ComPtr`) kullanımı planlanıyor (tam
  C++/WinRT projeksiyonu değil) — Media Foundation'ın klasik COM arayüzleri
  için daha az risk, ama proje şablonu ilk build'de ayarlanmaya ihtiyaç
  duyabilir (vcxproj elle yazılıyor, Visual Studio sihirbazı kullanılmadı).
- Placeholder ikonlarının gerçek görsel kalitesi (basit şekil/renk) ilk
  kullanıcı testinde değerlendirilecek; şu an "kişisel veri yok, düz ve basit"
  hedefleniyor, tasarım kalitesi ayrı bir iterasyon konusu.

## Kaynaklar

- https://learn.microsoft.com/en-us/windows/win32/api/mfvirtualcamera/nf-mfvirtualcamera-mfcreatevirtualcamera
  (2026-07-23'te bu oturumda çekilip doğrulandı: friendlyName suffix, UI thread
  deadlock uyarısı, kategori varsayılanları, E_ACCESSDENIED anlamları.)
- https://learn.microsoft.com/en-us/windows/win32/api/mfvirtualcamera/nn-mfvirtualcamera-imfvirtualcamera
  (2026-07-23'te bu oturumda çekilip doğrulandı: Start/Stop/Shutdown/Remove/
  GetMediaSource metot listesi.)
- https://learn.microsoft.com/en-us/samples/microsoft/windows-driver-samples/simplemediasource-sample/
- `docs/virtual-camera.md`, `docs/architecture.md` (önceki oturumun kararları,
  bu spec onlarla tutarlı, üzerine inşa ediyor).
