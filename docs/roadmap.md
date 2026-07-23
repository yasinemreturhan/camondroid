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

Spec ([docs/superpowers/specs/2026-07-23-windows-virtual-camera-design.md](superpowers/specs/2026-07-23-windows-virtual-camera-design.md))
ve plan ([docs/superpowers/plans/2026-07-23-windows-virtual-camera.md](superpowers/plans/2026-07-23-windows-virtual-camera.md))
yazıldı; v1 kapsamı Session lifetime, NV12-only, D3D11 yok, 5 düz renk
placeholder, System lifetime/Windows 10/çoklu kamera ayrı faz. `PhoneCam.VirtualCamera`
(yönetilen: BGRA→NV12 dönüşüm, lifecycle state machine, hata eşleme,
`PhoneCam.App` bağlantısı) yazıldı ve bu ortamda derlenip test edildi.
`PhoneCam.VirtualCamera.Native` (C++/WinRT `MFCreateVirtualCamera` custom
media source, Microsoft'un genel `SimpleMediaSource` örneğinden uyarlandı,
FrameHub, placeholder üretimi, HKCU CLSID self-registration) yazıldı ama bu
ortamda Windows toolchain'i olmadığı için hiç derlenmedi — ilk Windows 11
build'i kabul kapısıdır, plan bunun için düşük riskli bir Milestone 0
(sadece düz mavi kare üreten minimal source) sıralıyor. Sonraki adım
kullanıcının Windows 11 makinesinde derleyip OBS/Zoom/Teams/Discord'da
gerçek testtir.

### Faz 7 — USB

USB tethering adaptör seçimi ve sistem ayarı yönlendirmesi tamam. Bağlantı kaybı
artık aktif PING/PONG kalp atışı ve sınırlı okuma timeout'una dayanıyor (Android
periyodik ping gönderir; Android ve masaüstü simetrik idle-timeout ile sessiz
kalan bağlantıyı bırakır), böylece kablo çıkışı/route değişimi eskisi gibi
sınırsız blocking read'de asılı kalmıyor ve masaüstü ölü bağlantıyı serbest
bırakarak telefonun "başka oturum aktif" hatası almadan yeniden bağlanmasına
izin veriyor. Şarj/batarya artık `ThermalPolicy` girdisi: %15 uyarı, %5 koşulsuz
acil durdurma, şarjda NONE için hafif ek ihtiyat; hepsi birim testli. Sonraki
kapılar fiziksel Windows/Linux/Android matrisi ve WebRTC ölçümü; ardından ayrı
AOA spike. Kamera/encoder'ı reconnect penceresinde canlı tutma (şu an her
denemede sıfırdan açılıyor) ayrı ve daha riskli bir iş olarak kalıyor.

### Faz 8–10

OBS WebSocket/telemetri dock; capability-gated focus/ISO/shutter/WB/OIS/EIS; WebRTC Opus
ve zaman damgalı A/V senkronu; diagnostics; APK/AAB/Windows installer,
signing/update, SBOM ve gizlilik politikası.

### Faz 11 — iOS ve çoklu cihaz

Android WebRTC transport stabilize olduktan sonra Swift/AVFoundation iOS
foreground istemcisi. Önce 2–4 bağımsız telefon session'ı ve OBS device selector;
aynı telefonda concurrent lens yalnız ayrı capability/thermal modülü.

Hiçbir açık faz, klasör veya README bulunduğu için tamamlanmış sayılmaz.
