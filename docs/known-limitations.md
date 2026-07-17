# Bilinen sınırlamalar

- Kod otomatik build/lint/unit/TLS integration testlerini geçer; fiziksel Android
  + Windows 11 uçtan uca testi henüz yapılmadı. Gecikme hedefleri doğrulanmış değil.
- İlk bağlantı QR endpoint'iyle yapılır. mDNS cihaz listesi henüz yoktur.
- MVP transport sertifika-pinned TLS/TCP'dir. WebRTC jitter, NACK/PLI, packet-loss
  ve congestion control bulunmaz; kayıplı ağda head-of-line gecikmesi oluşabilir.
- Windows preview/OBS yolu FFmpeg executable gerektirir; binary dağıtıma dahil
  değildir. Runtime bulunamazsa uygulama açık hata gösterir.
- OBS çıktısı localhost UDP Media Source'tur. `PhoneCam Virtual Camera` adlı gerçek
  Windows sistem webcam'i implement edilmedi ve uygulama bunu varmış gibi kaydetmez.
- `MFCreateVirtualCamera` Windows 11 build 22000+ ve native C++/WinRT media source
  gerektirir; Linux build sonucu Windows runtime doğrulaması değildir.
- Ses/Opus, USB, manual camera controls, mDNS, OEM yardım ekranları, diagnostics
  paketi, installer/signing ve auto-update MVP adayında yoktur.
- Android streaming sırasında yerel canlı preview fan-out yoktur; kamera servisin
  tek sahipliğindedir. UI bağlantı/telemetri durumunu göstermeye devam eder.
- Termal politika bitrate ve mevcut düşük çözünürlük fallback'ini uygular. FPS
  düşüşü yalnız cihaz için ayrıca capability-doğrulanmış profil eklendiğinde güvenle
  etkinleştirilecektir; unsupported FPS zorlanmaz.
- OEM private kamera lensleri Camera2'de görünmeyebilir; uygulama bunları açamaz.
  Lens etiketi metadata tabanlı tahmindir; macro güvenilir çıkarılamaz.
- Thermal headroom NaN/unsupported olabilir; Celsius gösterilmez. Ekran kapalı ve
  HyperOS/OneUI/Oppo/Vivo servis davranışı gerçek cihaz matrisi gerektirir.
- Proje ana dağıtım lisansı seçilmedi; FFmpeg build lisansı/patent, SBOM ve signing
  incelemesi olmadan release yapılmamalıdır.
