# Ürün gereksinimleri

## Amaç

PhoneCam Pro, kullanıcının açık eylemiyle Android kamerasını aynı yerel ağ veya
USB üzerinden Windows'a aktaran; düşük gecikme, güvenli eşleştirme, termal koruma
ve sistem webcam uyumluluğu sağlayan bir platformdur. Gecikme rakamları cihaz ve
ağ bağımlı hedeflerdir, garanti değildir.

## Kullanıcı sonuçları

1. Kullanıcı OEM'in üçüncü taraflara gerçekten sunduğu ön, arka ve fiziksel
   lensleri özellikleriyle görür; tahmini lens adı kesin bilgi gibi sunulmaz.
2. Telefon ve tek bir yetkili bilgisayar QR ile eşleşir; eşleşme olmadan medya
   veya kontrol kanalı açılamaz.
3. 720p/1080p 30 FPS ve destekleyen cihazlarda 60 FPS H.264 akışı yerel Wi-Fi üzerinden Windows önizlemesine ve
   `PhoneCam Virtual Camera` çıkışına ulaşır.
4. Akış görünür bir kullanıcı eylemiyle başlar, kamera tipi foreground service
   ve kalıcı bildirimle ekran kapalıyken devam eder.
5. Thermal status/headroom, batarya ve bağlantı ölçümleri görünürdür; zorunlu
   termal politika kaliteyi düşürür veya güvenli kapatır.
6. Beklenmeyen bağlantı kaybı 1, 2, 5, 10 ve 30 saniyelik üst sınırlı exponential
   backoff ile toparlanır; manuel durdurma yeniden bağlanmayı engeller.

## MVP kabul ölçütleri

Bu bölüm ürün kabul hedefidir. Gerçekleşen ve açık maddeler için
`docs/reports/phase-3-5-mvp.md` ve `docs/known-limitations.md` esas alınır.

- Android 10+ gerçek cihazda kamera izni, keşif, seçim ve yerel önizleme çalışır.
- Yalnızca kamera ve encoder kesişiminde desteklenen 720p/1080p 30/60 FPS profilleri
  seçilebilir.
- Android ve Windows aynı ağda mDNS ile birbirini bulur.
- QR eşleştirme tek kullanımlık, süreli ve replay korumalıdır.
- WebRTC H.264 alımı Windows'ta donanım destekli decode edilmeye çalışılır ve
  canlı önizleme gösterilir.
- Camera foreground service kullanıcı görünürken başlatılır ve bildirimden
  durdurulabilir.
- Severe ve üstü termal durumlar kaliteyi zorunlu düşürür; Emergency/Shutdown
  kamerayı tekrar otomatik açmadan kapatır.
- Windows 11 build 22000+ üzerinde NV12 sanal kamera OBS'de Video Capture Device
  olarak seçilebilir. Geçiş durumları açıklayıcı placeholder kare üretir.
- Ağ kesildikten sonra uygun koşullarda beş saniye içinde akışın dönmesi hedeflenir.
- Ham görüntü/ses, anahtar, token veya ağ parolası loglanmaz.

## MVP dışında

Bulut hesabı, internet relay, kayıt, cloud storage, 4K60, çoklu eşzamanlı telefon,
AI arka plan kaldırma, Bluetooth mikrofon ve ağır filtreler MVP dışındadır.

## Fonksiyonel sınırlar

- Kamera cihazı ve codec kabiliyetleri çalıştırma anında sorgulanır; kamera ID ve
  destek varsayılmaz.
- Mikrofon izni bağımsızdır; reddi video akışını durdurmaz.
- Desteklenmeyen manuel kontrol saklanır veya neden pasif olduğu açıklanır.
- OEM'in gizlediği fiziksel kameraya private API ile erişilmez.
- Kullanıcı termal korumayı kapatamaz; yalnızca Standart/Agresif seçer.

## Kalite hedefleri

| Yol | Profil | Uçtan uca hedef |
|---|---|---:|
| Wi-Fi 5/6 | 720p30 | <100 ms |
| Wi-Fi 5/6 | 1080p30 | <150 ms |
| USB | desteklenen profil | <80 ms |

30 FPS için 29–30 FPS, 60 FPS için 58–60 FPS; yeniden bağlantı için beş saniye
ve kamera geçişinde çökmesiz çalışma hedeflenir. Cihaz matrisi olmadan bu değerler
ürün vaadi olarak yayımlanmaz.
