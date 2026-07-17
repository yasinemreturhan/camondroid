# PhoneCam Pro v0.3.0 MVP

Bu yayın, kaynak kod derlemeden fiziksel cihaz testi yapmak isteyenler için
hazırlanmış **imzasız bir MVP ön sürümüdür**.

## İndirilecek dosyalar

- `PhoneCam-Pro-Android-v0.3.0-mvp-debug.apk`: Android 10+ test APK'sı
- `PhoneCam-Pro-Windows-x64-v0.3.0-mvp.zip`: Windows 10/11 x64 self-contained paket
- `SHA256SUMS.txt`: dosya bütünlüğü özetleri

## Hızlı kurulum

1. Android APK'yı telefona indirip açın. İstendiğinde yalnız kullandığınız
   tarayıcı veya dosya yöneticisi için bilinmeyen uygulama yükleme izni verin.
2. Windows ZIP'ini tamamen bir klasöre çıkarın.
3. ZIP içindeki `Install-FFmpeg.cmd` dosyasını bir kez çalıştırın.
4. `PhoneCam.Pro.exe` dosyasını açın.
5. Telefon ve bilgisayar aynı Wi-Fi ağındayken Windows'taki QR kodu Android
   uygulamasıyla tarayın, kamera/profil seçin ve yayını başlatın.

Windows paketi .NET kurulumu gerektirmez. FFmpeg lisans nedeniyle pakete dahil
değildir; paket içindeki yardımcı komut Windows Package Manager üzerinden
`Gyan.FFmpeg.Essentials` kurar.

## Bu MVP'de çalışan akış

- Camera2 lens keşfi ve açılabilir kamera doğrulaması
- 720p30 / 1080p30 H.264 yayın
- QR eşleştirme, sertifika sabitlemeli TLS ve güvenli anahtar saklama
- Windows canlı önizleme ve telemetri
- Foreground service ile kontrollü ekran kapalı kullanım
- Termal kalite düşürme ve güvenli durdurma
- Bağlantı kopunca otomatik yeniden bağlanma
- OBS Media Source için `udp://127.0.0.1:5600` çıkışı

## Önemli sınırlamalar

- APK Android debug anahtarıyla imzalanmıştır; Play Store/production paketi değildir.
- Windows executable kod imzalı değildir; SmartScreen uyarısı çıkabilir.
- Gerçek Windows Media Foundation sanal kamerası henüz yoktur. Bu sürüm OBS'de
  standart Video Capture Device olarak görünmez; Media Source kullanılır.
- mDNS cihaz listesi, ses, USB ve internet relay bu sürümde yoktur.
- Fiziksel Android/Windows cihaz matrisi henüz tamamlanmamıştır.

Kurulum, eşleştirme, OBS ve sorun giderme ayrıntıları için
[README](https://github.com/yasinemreturhan/camondroid#hazır-paketleri-indirme)
belgesini okuyun.
