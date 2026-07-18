# Bilinen sınırlamalar

- Kod otomatik build/unit/TLS integration testlerini geçer; fiziksel Android +
  Windows/Linux uçtan uca matrisi tamamlanmadı. Gecikme hedefleri doğrulanmış değil.
- İlk bağlantı QR endpoint'iyle yapılır. mDNS cihaz listesi henüz yoktur.
- MVP transport sertifika-pinned TLS/TCP'dir. WebRTC jitter, NACK/PLI, packet-loss
  ve congestion control bulunmaz; kayıplı ağda head-of-line gecikmesi oluşabilir.
- Windows preview/OBS yolu FFmpeg executable gerektirir; binary dağıtıma dahil
  değildir. Runtime bulunamazsa uygulama açık hata gösterir.
- Native OBS eklentisi tek `PhoneCam Pro` source sağlar fakat v0.1'de companion
  Windows/Linux alıcısının localhost relay'ine bağlıdır; telefona doğrudan bağlanmaz.
  `PhoneCam Virtual Camera` adlı gerçek Windows sistem webcam'i implement edilmedi.
- `MFCreateVirtualCamera` Windows 11 build 22000+ ve native C++/WinRT media source
  gerektirir; Linux build sonucu Windows runtime doğrulaması değildir.
- Telefon mikrofonu 48 kHz mono PCM olarak TLS üzerinden taşınır ve Windows'ta
  OBS için ayrı bir Opus/Ogg UDP kaynağına çevrilir. Telefonda native Opus encode,
  tam zaman damgalı A/V senkronu ve Windows sistem sanal mikrofonu henüz yoktur.
- Manual camera controls, mDNS, OEM yardım ekranları, diagnostics paketi,
  installer/signing ve auto-update MVP adayında yoktur.
- USB tethering/IP adaptör seçimi vardır ancak fiziksel OEM/driver matrisi henüz
  tamamlanmadı. Uygulama tethering'i programatik açmaz; USB etiketi interface
  adına dayalı tahmindir. AOA/direct bulk transport henüz yoktur.
- Android streaming sırasında yerel canlı preview fan-out yoktur; kamera servisin
  tek sahipliğindedir. UI bağlantı/telemetri durumunu göstermeye devam eder.
- 60 FPS yalnız Camera2 çıkış süresi, FPS aralığı ve donanımsal H.264 encoder
  kesişimi doğrulandığında gösterilir. Gerçek sürdürülebilir FPS/ısınma yine fiziksel
  cihaz testine bağlıdır; Moderate durumda mevcut 30 FPS fallback'i uygulanır.
- Döndürme Windows GPU/CPU hattında yapılır. Döndürme aktifken OBS relay H.264'ü
  `libx264` ile yeniden encode eder; FFmpeg build'inin bu encoder'ı içermesi gerekir
  ve PC yükü/dönüş gecikmesi artabilir.
- Windows önizlemesi en yeni kareyi gösterir ve UI yetişemediğinde eski kareleri
  bilinçli birleştirir. `UI birleştirilen` sayacı ağ kaybı değil, masaüstü çizim
  hattının atladığı eski önizleme kareleridir.
- Torch yalnız aktif Camera2 ID'si `FLASH_INFO_AVAILABLE` bildiriyorsa kullanılabilir.
- OEM private kamera lensleri Camera2'de görünmeyebilir; uygulama bunları açamaz.
  Lens etiketi metadata tabanlı tahmindir; macro güvenilir çıkarılamaz.
- Thermal headroom NaN/unsupported olabilir; Celsius gösterilmez. Ekran kapalı ve
  HyperOS/OneUI/Oppo/Vivo servis davranışı gerçek cihaz matrisi gerektirir.
- Proje ana dağıtım lisansı seçilmedi; FFmpeg build lisansı/patent, SBOM ve signing
  incelemesi olmadan release yapılmamalıdır.
- Linux identity/private-key saklama dosya sistemi `0700/0600` izinlerine dayanır;
  Secret Service/libsecret entegrasyonu henüz yoktur. İlk paket yalnız x64
  Ubuntu/Debian içindir; ARM64/Flatpak/AppImage doğrulanmadı.
- OBS eklentisi Ubuntu paketli OBS 30 üzerinde build/runtime smoke testinden geçti;
  Windows eklenti build script'i mevcut olsa da Windows OBS runtime testi yapılmadı.
