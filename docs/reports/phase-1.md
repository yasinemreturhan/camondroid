# Faz 1 raporu — Teknik keşif

## Tamamlananlar

- Gereksinimler MVP ve sonraki fazlara ayrıldı.
- Camera2 physical/logical kamera sınırları resmi Android belgeleriyle doğrulandı.
- MediaCodec Surface pipeline ve encoder low-latency riskleri belirlendi.
- Android foreground camera service/while-in-use kuralları doğrulandı.
- Thermal status/headroom örnekleme ve Celsius göstermeme kararı kaydedildi.
- WebRTC, USB, OBS, güvenlik ve lisans seçenekleri karşılaştırıldı.
- Windows 11 Media Foundation virtual camera yöntemi ve native interop sınırı
  doğrulandı.
- Mimari, protokol v1 şemaları, test stratejisi ve monorepo sınırları oluşturuldu.

## Test edilenler

- Belgelerdeki kritik kararlar Android Developers, Microsoft Learn, WebRTC ve
  OBS resmi kaynaklarıyla çapraz kontrol edildi.
- Protocol JSON dosyaları parse edilebilir biçimde oluşturuldu.

## Bilinen sorunlar

- libwebrtc upstream commit ve reproducible native build henüz seçilmedi.
- Windows virtual camera spike gerçek Windows 11 runner'da yapılmadı.
- USB tethering/AOA gecikme ve driver UX ölçümü yapılmadı.
- Proje ana dağıtım lisansı ürün sahibi tarafından seçilmedi.

## Cihaz veya sistem kısıtlamaları

- OEM'in Camera2'de gizlediği lensler üçüncü taraf uygulamadan ayrı açılamaz.
- `MFCreateVirtualCamera` Windows build 22000+ gerektirir.
- Android foreground camera service yalnız görünür kullanıcı eylemiyle güvenli
  biçimde başlatılabilir.

## Sonraki adım

- Faz 2 yerel Android prototipini gerçek Samsung/Pixel/Xiaomi cihazlarda çalıştır
  ve capability dump/preview-switch sonuçlarını topla.
