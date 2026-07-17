# Faz 3–5 MVP aday raporu

## Tamamlananlar

- Android Surface tabanlı hardware-first H.264 encoder ve Camera2 record session.
- Versioned PCP1 binary framing; JSON pair/auth/config/control/telemetry mesajları.
- QR expiry + tek kullanımlık secret, desktop certificate pinning ve cihaz token'ı.
- Android Keystore korumalı pairing, Windows DPAPI token-hash storage.
- Camera foreground service, notification stop/switch, bounded frame kuyruğu.
- 1/2/5/10/30 saniye reconnect; manual ve thermal stop reconnect kilidi.
- Thermal bitrate/fallback, 30 saniye Critical grace, Emergency/Shutdown stop.
- .NET WPF TLS receiver, FFmpeg preview ve OBS localhost UDP geçici çıkışı.

## Test edilenler

- Android: `./gradlew test lint assembleDebug` — başarılı.
- Android domain/network/media: lens, profil, thermal policy, Annex-B ve protocol testleri.
- Desktop: solution restore/build — 0 warning, 0 error.
- Desktop: 13 test — protocol sınırları, JSON wire names, backoff, pairing replay ve
  gerçek TLS server üzerinde pair → token auth akışı başarılı.

## Bilinen sorunlar

- mDNS ve WebRTC production transport henüz yok.
- FFmpeg runtime dependency otomatik installer'a dahil değil.
- Sistem sanal kamerası değil, OBS Media Source geçici çıkışı var.
- Ses, USB ve diagnostics kapsam dışı.

## Cihaz veya sistem kısıtlamaları

- Android kamera/encoder, screen-off ve thermal sonuçları OEM'e bağlıdır.
- Windows WPF cross-build edildi; Windows runtime bu Linux ortamında açılmadı.
- Fiziksel telefon-Windows uçtan uca gecikme/uzun kullanım ölçülmedi.

## Sonraki adım

- Gerçek Android + Windows 11 makinede QR, 720p/1080p, camera switch, ekran kapalı,
  Wi-Fi kes/reconnect ve OBS Media Source smoke testi; ardından mDNS ve Faz 6 native
  Media Foundation virtual camera.
