# Çoklu kamera mimarisi

“Çoklu kamera” iki farklı özelliktir ve aynı fazda ele alınmayacaktır.

## Öncelik 1 — birden fazla telefon

İlk hedef aynı masaüstüne 2–4 Android/iOS telefon bağlamaktır. Her telefon
bağımsız `DeviceSession` actor/state machine, PeerConnection, decoder queue,
thermal policy ve reconnect budget alır. Bir cihazın donması diğer oturumu
bloklamaz.

```text
Phone A WebRTC ─> DeviceSession A ─┐
Phone B WebRTC ─> DeviceSession B ─┼─> MediaHub ─> Preview / OBS / VirtualCamera slots
Phone C WebRTC ─> DeviceSession C ─┘
```

Mevcut tek `_connection`, tek decoder ve sabit 5600/5602 portları multi-device
için yeterli değildir. Hedef sınırlar:

- `DeviceRegistry`: eşleşmiş ve aktif cihazlar
- `DeviceSession`: bağlantı, signaling, media ve telemetry sahibi
- `MediaHub`: latest-frame/audio ring ve consumer fan-out
- `OutputSlot`: bir cihaz, otomatik switch veya compositor layout eşlemesi
- yerel IPC: OBS plugin ve virtual camera'ya device list/status; token taşımaz

OBS'de her `PhoneCam Pro` source instance'ı bir `deviceId` veya `outputSlot`
seçer. Google Meet/Teams/Zoom tarafında OBS plugin görünmez; işletim sistemi
sanal kamera gerekir. Varsayılan ürün tek kararlı `PhoneCam Virtual Camera`
sunup masaüstünden kaynağı değiştirir. Profesyonel mod daha sonra sabit
`PhoneCam Slot 1..4` cihazları kaydedebilir. Windows yolu current-user
`MFCreateVirtualCamera`; Linux yolu opsiyonel `v4l2loopback` olur.

Kaynaklar: [Windows MFCreateVirtualCamera](https://learn.microsoft.com/en-us/windows/win32/api/mfvirtualcamera/nf-mfvirtualcamera-mfcreatevirtualcamera),
[OBS Linux virtual camera/v4l2loopback](https://obsproject.com/kb/virtual-camera-troubleshooting).

## Öncelik 2 — aynı telefonda eşzamanlı lensler

Bu özellik daha pahalı ve daha az uyumludur. Android 11/API 30+
`CameraManager.getConcurrentCameraIds()` yalnız garanti edilen kamera kümelerini
verir. Aynı logical camera altındaki iki physical output için Camera2 session
kuralları ayrıca geçerlidir. iOS yalnız `AVCaptureMultiCamSession.isMultiCamSupported`
cihazlarda desteklenir.

Android kaynakları: [CameraManager concurrent IDs](https://developer.android.com/reference/android/hardware/camera2/CameraManager#getConcurrentCameraIds()),
[Camera2 multi-camera](https://developer.android.com/media/camera/camera2/multi-camera).

Bu mod varsayılan değildir: iki encoder/network track ısı, bellek ve bant
genişliğini belirgin artırır. İlk profil en fazla iki 720p30 track; Severe termal
durumda ikinci lens kapanır. Capability seti dışındaki kombinasyon denenmez.

## Stabilite kapıları

- 1/2/4 telefonla 60 dakika soak test
- bir kablonun çıkarılması ve tek session recovery
- Wi-Fi ve USB cihazların aynı anda çalışması
- OBS'de aynı cihazı iki source'un açması
- iki farklı virtual-camera consumer
- toplam bitrate admission control ve CPU/GPU/thermal budget
- cihaz isim çakışması ve kalıcı `deviceId`/slot eşlemesi
