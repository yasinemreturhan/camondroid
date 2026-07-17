# Windows sanal kamera

## Seçilen yöntem

Windows 11 build 22000+ için Media Foundation `MFCreateVirtualCamera` ve custom
software camera source seçildi. Current-user erişim admin gerektirmez; kalıcı
kayıt aynı CLSID/friendly-name parametreleriyle yeniden açılır. Kaynak adı ürün
markası tekrarına göre normalize edilerek kullanıcıya `PhoneCam Virtual Camera`
olarak gösterilmelidir; Windows'un ekleyebileceği suffix gerçek OS testinde
doğrulanır.

Media Foundation managed API sunmadığı için implementasyon C++/WinRT native
modüldür. WPF host yalnız kararlı C ABI/interop facade kullanır.

## Modüller

```text
PhoneCam.VirtualCamera/
  Abstractions/
  WindowsMediaFoundation/
  FrameConverter/
  DeviceRegistration/
  Diagnostics/
PhoneCam.VirtualCamera.Native/
  MediaSource/
  MediaStream/
  Registration/
  Interop/
```

## Frame sözleşmesi

İlk media types NV12 1280×720@30 ve 1920×1080@30'dur. Boyutlar decoder ve source
capability negotiation sonucudur; sabit varsayılmaz. Frame D3D11 texture veya
native NV12 buffer, stride, monotonic timestamp, duration, color space ve
discontinuity flag taşır. YUY2/BGRA yalnız consumer uyumluluk testi gerektirirse;
MJPEG yalnız son fallback olarak eklenir.

## Durum kareleri

Telefon bekleniyor, bağlantı kesildi, kamera değiştiriliyor, telefon aşırı ısındı
ve izin gerekli durumları media source içinde kişisel veri içermeyen yerel
placeholder'a dönüştürülür. Network thread sanal kamera request callback'ini
bloklamaz.

## Multi-client ve lifecycle

Tek `FrameHub` son kareyi immutable/referans sayımlı biçimde yayımlar. Her stream
consumer kendi sample request ve clock'unu yönetir. Yavaş consumer producer'ı
bloklamaz; en yeni frame'i alır ve drop metriği artar. Register/start/stop/remove
idempotenttir. Privacy denial `E_ACCESSDENIED` kullanıcı dostu açıklamaya çevrilir.

## Uyumluluk ve fallback

Modern API minimum build 22000'dir. Windows 10 için signed UMDF custom media
source/driver ayrı bir implementation ve dağıtım kararıdır. MVP Windows 10'da
OBS-only geçici ingest sunabilir ancak bunu sistem webcam desteği diye adlandırmaz.

Kaynaklar:

- https://learn.microsoft.com/en-us/windows/win32/api/mfvirtualcamera/nf-mfvirtualcamera-mfcreatevirtualcamera
- https://learn.microsoft.com/en-us/samples/microsoft/windows-driver-samples/simplemediasource-sample/
