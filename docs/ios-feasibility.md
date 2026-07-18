# iOS uygulanabilirlik planı

## Sonuç

iOS sürümü teknik olarak yapılabilir; fakat Android ile aynı “ekran kilitliyken
kamera devam eder” vaadi verilemez. Apple, uygulama arka plana gönderildiğinde
kamera kullanımını yasaklar ve capture session'ı `videoDeviceNotAvailableInBackground`
nedeniyle keser. iPad'deki desteklenen Split View/PiP multitasking kamera erişimi,
iPhone ekran kilidi veya genel background capture anlamına gelmez.

Kaynaklar: [Apple background camera interruption](https://developer.apple.com/documentation/avfoundation/avcapturesession/interruptionreason/videodevicenotavailableinbackground),
[iPad multitasking camera access](https://developer.apple.com/documentation/avkit/accessing-the-camera-while-multitasking-on-ipad).

## Önerilen iOS stack

- Swift ve SwiftUI
- AVFoundation kamera/lens keşfi ve capture
- VideoToolbox hardware H.264; WebRTC adapter'ı üzerinden Opus ve RTP/RTCP
- Network.framework + Bonjour discovery
- Keychain'de device identity ve pairing token
- `ProcessInfo.thermalState`, Low Power Mode ve `UIDevice` battery telemetry

VideoToolbox donanım encoder/decoder'a doğrudan erişir ve low-latency conferencing
konfigürasyonlarını destekler. Termal politika `nominal/fair/serious/critical`
durumlarını kullanır; Celsius tahmini yapılmaz.

Kaynaklar: [VideoToolbox](https://developer.apple.com/documentation/videotoolbox),
[ProcessInfo thermal state](https://developer.apple.com/documentation/foundation/processinfo/thermalstate-swift.enum),
[Bonjour](https://developer.apple.com/bonjour/).

## Kamera kapsamı

`AVCaptureDevice.DiscoverySession` ile wide, ultra-wide, telephoto ve TrueDepth
cihazları capability olarak listelenir. Aynı cihazda eşzamanlı ön/arka kamera
yalnız `AVCaptureMultiCamSession.isMultiCamSupported` ise açılır; hardware ve
system-pressure budget izlenir. Desteklenmeyen lens kesinmiş gibi gösterilmez.

Kaynak: [AVCaptureMultiCamSession](https://developer.apple.com/documentation/avfoundation/avcapturemulticamsession/).

## iOS kablolu bağlantı

Genel App Store uygulaması için güvenilir public “ham USB soketi” yoktur.
External Accessory, MFi accessory protokollerine yöneliktir; normal Windows/Linux
PC bağlantısını özel protokolle varsayamayız. Desteklenen ilk kablolu yol iPhone
Personal Hotspot over USB üzerinde aynı IP/WebRTC stack'idir. Windows'ta Apple
Devices veya iTunes gerektirir ve Personal Hotspot operatöre bağlı olabilir.

Kaynaklar: [Apple USB Personal Hotspot](https://support.apple.com/en-vn/guide/iphone/iph45447ca6/ios),
[External Accessory/MFi sınırı](https://developer.apple.com/documentation/externalaccessory).

## Faz sırası

1. Android WebRTC/USB transport'u stabilize et.
2. iOS capability/thermal/pairing prototipi.
3. 720p30 Wi-Fi WebRTC ve foreground lifecycle.
4. USB Personal Hotspot testi: iPhone↔Windows ve iPhone↔macOS/Linux.
5. MultiCam yalnız capability-gated opsiyonel modül.
