# Android kamera uyumluluğu

## Destek tabanı

Min SDK 29 (Android 10), target/compile SDK 35 başlangıç tabanıdır. Android 15+
her release CI ve fiziksel cihaz geçidinde ayrıca doğrulanır. Camera2 hardware
level LEGACY cihazlarda önizleme mümkün olabilir ancak manual/pro profil vaat
edilmez.

## Keşif kuralları

- Direct ID: `cameraIdList` içinde ve open/close probe başarılı.
- Logical: `LOGICAL_MULTI_CAMERA` capability bildirir.
- Physical child: logical kameranın `physicalCameraIds` setinde.
- Child direct listede değilse ayrı açılamaz; logical zoom davranışı kullanılabilir
  ama kullanıcıya ayrı lens seçimi garanti edilmez.
- `getCameraCharacteristics` veya open probe hatası capability sonucu olarak
  raporlanır, uygulama crash'i değildir.

Etiketler tahmindir. Horizontal FOV hesaplanabiliyorsa geniş/ana/tele ayrımı
yapılır; sensor size veya focal metadata yoksa `Bilinmeyen Kamera` kullanılır.
Macro metadata ile güvenilir çıkarılamaz. External/depth kameralar ayrı belirtilir.

## Profil doğrulama

Bir profil şu kesişimin tamamını karşılamalıdır:

1. Camera2 Surface/PRIVATE output size,
2. o boyutta minimum frame duration veya AE target FPS,
3. hardware encoder size/rate ve MIME desteği,
4. aynı session'daki preview + encoder stream kombinasyonu için configure smoke
   test,
5. termal policy üst sınırı.

UI yalnız bu doğrulamadan geçen kombinasyonları sunar. 50/60 FPS normal AE listesi
ile high-speed session listesi karıştırılmaz.

## OEM matrisi

| Üretici | Odak testi | Özel risk |
|---|---|---|
| Samsung | logical zoom, tele/ultrawide exposure | bazı physical ID'ler ayrı açılmaz |
| Xiaomi/HyperOS | ekran kapalı 30/60 dk, background kill | agresif power manager |
| Pixel | logical physical metadata, thermal headroom | HAL otomatik lens geçişi |
| Oppo/Vivo | FGS ve permission revoke | background restriction UI |
| OnePlus | encoder 1080p30/60 ve camera switch | vendor codec davranışı |

Her model için Android sürümü, security patch, camera IDs, hardware level,
stream configurations, codec listesi ve 30 dakikalık thermal trend artifact
olarak saklanır; kişisel frame saklanmaz.

## Kullanıcı mesajı

Physical child ayrı açılamıyorsa tam mesaj:

> Bu lens telefon üreticisi tarafından üçüncü taraf uygulamalara ayrı kamera
> olarak sunulmuyor.

Uygulama private/hidden API, kamera ID tahmini veya başka uygulamanın ayrıcalığını
taklit etmez.
