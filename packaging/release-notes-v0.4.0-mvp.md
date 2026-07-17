# PhoneCam Pro v0.4.0 MVP

Bu fiziksel test sürümü akış kararlılığı, capability-doğrulanmış 60 FPS,
masaüstü/OBS döndürme ve Camera2 torch kontrolünü ekler.

## Değişiklikler

- Windows decoder kuyruğundaki düşüşler artık sayılır ve arayüzde gösterilir.
- H.264 verisi gelmeye devam ederken decoder 0,9 saniye ilerlemezse veya decoder
  kuyruğu örnek düşürürse telefondan otomatik keyframe istenir. İstekler saniyede
  en fazla bir kez gönderilir.
- Android H.264 keyframe aralığı düşük gecikmeli kurtarma için 2 saniyeden
  1 saniyeye düşürüldü.
- 720p/1080p 60 FPS yalnız Camera2 çıkış süresi, AE FPS aralığı ve donanımsal
  H.264 Surface encoder aynı profili destekliyorsa listelenir.
- 60 FPS profillerinde uygun bitrate kullanılır. `MODERATE` termal durumda servis
  desteklenen 30 FPS fallback profiline döner.
- Windows'ta 0/90/180/270 derece döndürme eklendi. Dönüş masaüstü önizlemesine
  ve OBS Media Source çıkışına uygulanır; telefon tarafında ek ısı üretmez.
- Windows'tan seçili Camera2 lensinin torch/flaşı açılıp kapatılabilir. Lens bunu
  desteklemiyorsa Android özelliği zorlamaz ve anlaşılır hata döndürür.
- Android sürümü `0.4.0-mvp`, version code `4` oldu.

## Test kurulumu

Bu sürümde Android APK ve Windows ZIP birlikte güncellenmelidir:

1. Telefonda v0.4.0 APK'yı mevcut sürümün üzerine kurun.
2. Eski Windows uygulamasını kapatın ve v0.4.0 ZIP'ini yeni klasöre çıkarın.
3. Önce 720p30 ile 5 dakika deneyip decoder kuyruk kaybını izleyin.
4. Telefonda listeleniyorsa 720p60, ardından 1080p60 deneyin. Listelenmeyen
   60 FPS profili cihaz tarafından uçtan uca doğrulanmamıştır.
5. Döndürme ve torch düğmelerini hem Windows önizlemesinde hem OBS'de doğrulayın.

Mikrofon/Opus bu pakette henüz yoktur. Kamera v0.4 fiziksel testinden sonra ayrı
ses hattı olarak eklenecektir. Gerçek Windows sanal kamerası da henüz yoktur;
OBS Media Source adresi `udp://127.0.0.1:5600` olarak kalır.
