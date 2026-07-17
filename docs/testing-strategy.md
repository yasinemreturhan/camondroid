# Test stratejisi

## Piramit

1. Saf domain unit: lens classifier, profile intersection, thermal policy,
   backoff, protocol parser/versioning, error mapping.
2. Platform adapter: fake CameraManager/codec catalog; Android instrumentation;
   Windows MF/D3D integration harness.
3. Gerçek cihaz uçtan uca: capture→transport→decode→virtual camera consumer.
4. Uzun süre/chaos: thermal, network switch, permission revoke, sleep/resume.

## Android

- Kamera enumeration ve logical/physical child birleştirme
- Lens etiketinin estimated/unknown davranışı
- Resolution/FPS ve encoder capability kesişimi
- Permission denial/revoke
- Preview session start/switch/close ve cancellation
- Camera in-use/configure failure state transition
- Encoder Annex-B dönüşümü ve protocol frame round-trip
- FGS visible-start, notification actions, screen-off ve OEM kill (fiziksel cihaz)
- Thermal policy/status/headroom unsupported/hysteresis

Framework bağımlı testler gerçek cihazda koşar. Kamera yoksa test `assumption`
ile skip olur; pass gibi raporlanmaz.

## Windows

- PCP1 frame length/version/type ve TLS pair/auth integration
- FFmpeg H.264 decoder format change ve corrupted frame recovery
- D3D11→NV12 conversion pixel/stride/timestamp
- Virtual media source negotiation ve placeholder frame
- İki eşzamanlı consumer, yavaş consumer, close/reopen
- Pairing replay/revoke ve protocol version
- 1/2/5/10/30 backoff + manual stop
- OBS localhost UDP Media Source ve ileride standard virtual camera/WebSocket

## Fiziksel matris

Samsung, Xiaomi, Pixel, Oppo, Vivo, OnePlus; Android 10, 12, 13, 14, 15+.
Tek cihaz bütün hücreleri temsil etmez. Özellikle HyperOS için ekran açık/kapalı,
şarjlı/şarjsız 30/60/120 dakikalık session yapılır. Windows 11 build 22000,
23H2 ve 24H2; OBS, Zoom, Teams, Discord ve Chromium browser smoke test edilir.

## Performans ölçümü

Telefon capture timestamp'i authenticated telemetry ile frame RTP timestamp'ine
bağlanır; Windows decode/present/virtual-source zamanları monotonic clock ile
işaretlenir. Clock offset ping/pong ile tahmin edilir. LED/QR high-speed camera
harici doğrulaması örnek cihazlarda yapılır. Ortalama yanında p50/p95/p99, drop,
jitter ve reconnect süresi raporlanır.

## Release kapıları

- Android/Desktop unit test ve build yeşil
- En az bir cihazda 2 saat leak/thermal testi
- Kamera switch 100 tekrar crash yok
- Network loss 100 tekrar ve recovery hedefi raporu
- Virtual camera multi-consumer testi
- Secret/log redaction ve dependency vulnerability/license scan
- İmzalı APK/AAB ve Windows installer temiz makine smoke testi
