# Yol haritası ve durum

## Tamamlanan otomasyon kapsamı

- **Faz 1 belge keşfi:** tamam; fiziksel spike kapıları açık.
- **Faz 2 Android kamera prototipi:** kod/build/unit/lint tamam.
- **Faz 3 dikey Wi-Fi önizleme:** QR pairing, pinned TLS, H.264, WPF preview,
  telemetry ve reconnect tamam. mDNS ve WebRTC üretim transport'u açık.
- **Faz 4 foreground service:** kod ve lint tamam. Screen-off/OEM fiziksel testi açık.
- **Faz 5 termal koruma:** bitrate/fallback, Critical grace ve safety stop tamam.
  Gerçek throttling/charging/hysteresis uzun testi açık.
- **OBS geçici MVP:** localhost UDP Media Source tamam.
- **v0.4 medya iyileştirmeleri:** decoder watchdog/otomatik keyframe,
  capability-gated 60 FPS, Windows/OBS döndürme ve Camera2 torch kontrolü tamam;
  fiziksel Android + Windows testi açık.
- **v0.5 akıcılık ve ses:** pooled decode buffer, latest-frame WPF sunumu,
  önizleme istatistikleri, yatay ayna ve isteğe bağlı 48 kHz telefon mikrofonu ile
  OBS Opus/Ogg çıkışı tamam; fiziksel Android + Windows senkron/gecikme testi açık.
- **v0.6 Linux/OBS geliştirme adayı:** Avalonia Linux alıcısı, Unix izinli güvenli
  storage, Debian paketleme ve tek native `PhoneCam Pro` OBS kaynağı yerel olarak
  tamam; fiziksel Android + Linux testi ve imzalı/private release açık.

## Açık fazlar

### Faz 3 üretim kapıları

- mDNS discovery ve bulunan cihaz listesi
- Kayıplı Wi-Fi ölçümü; gerekirse WebRTC RTP/DataChannel adapter'ı
- Native Windows decoder/D3D11 optimizasyonu

### Faz 6 — Windows sanal kamera

C++/WinRT custom Media Foundation source, `MFCreateVirtualCamera`, NV12 frame hub,
status placeholder, current-user registration ve OBS/Zoom/Teams/Discord testleri.

### Faz 7 — USB

USB tethering adaptör seçimi ve sistem ayarı yönlendirmesi geliştirme ağacında
başladı. Sonraki kapılar fiziksel Windows/Linux/Android matrisi, route-change
reconnect, WebRTC ölçümü; ardından ayrı AOA spike ve şarj kaynaklı thermal policy.

### Faz 8–10

OBS WebSocket/telemetri dock; capability-gated focus/ISO/shutter/WB/OIS/EIS; WebRTC Opus
ve zaman damgalı A/V senkronu; diagnostics; APK/AAB/Windows installer,
signing/update, SBOM ve gizlilik politikası.

### Faz 11 — iOS ve çoklu cihaz

Android WebRTC transport stabilize olduktan sonra Swift/AVFoundation iOS
foreground istemcisi. Önce 2–4 bağımsız telefon session'ı ve OBS device selector;
aynı telefonda concurrent lens yalnız ayrı capability/thermal modülü.

Hiçbir açık faz, klasör veya README bulunduğu için tamamlanmış sayılmaz.
