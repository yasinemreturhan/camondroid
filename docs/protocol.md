# PhoneCam Protocol v1 (PCP1)

## Taşıma

MVP, sertifika izi QR ile doğrulanan TLS 1.2/1.3 TCP bağlantısı kullanır. Video,
telemetri ve kontrol aynı bağlantıda fakat ayrı frame tiplerindedir. İnternet
signaling/relay yoktur. Maksimum payload ayrıştırmadan önce 16 MiB ile sınırlanır.

## Binary frame

Tüm sayılar big-endian'dır.

| Offset | Boyut | Alan |
|---:|---:|---|
| 0 | 4 | magic `PCP1` (`0x50435031`) |
| 4 | 1 | major version (`1`) |
| 5 | 1 | frame type |
| 6 | 2 | flags |
| 8 | 4 | payload byte length |
| 12 | 8 | timestamp microseconds |
| 20 | 8 | sequence |
| 28 | N | payload |

Frame tipleri: pair request/ack `1/2`, auth request/ack `3/4`, video config/NAL
`10/11`, telemetry `12`, audio config/PCM `13/14`, control `20`, ping/pong
`30/31`, error/end `40/41`.
Video flags: bit 0 keyframe, bit 1 codec config. Video payload Annex-B H.264'tür;
diğer MVP payload'ları UTF-8 JSON'dur.

## Eşleştirme ve auth

QR URI biçimi:

```text
phonecam://pair?host=...&port=45820&fp=<64 hex>&nonce=...&secret=...&expires=<unix-sec>
```

Telefon `pair_request` içinde protocol version, QR nonce/secret, kalıcı phone ID
ve görünen ad gönderir. Desktop expiry ve tek kullanımı doğrular; `pair_ack`
256-bit device token döndürür. Sonraki yayın bağlantıları `auth_request` ile
phone ID + token gönderir. Token yalnız sabitlenmiş TLS içindedir.

## Medya ve kontrol

Auth sonrası Android önce şunu yollar:

```json
{"codec":"H264","width":1280,"height":720,"fps":30,"bitrateKbps":3000}
```

Ardından sıralı `video_nal` frame'leri ve iki saniyede bir telemetry gelir.
Desktop'ın kontrol payload'ı:

```json
{"version":1,"type":"switch_camera","cameraId":null,"bitrateKbps":null,"torchEnabled":null,"microphoneEnabled":null}
```

MVP control türleri `switch_camera`, `request_keyframe`, `set_bitrate`,
`set_torch`, `set_microphone` ve `stop`tur. `set_torch` boolean `torchEnabled`
taşır ve yalnız aktif Camera2 ID'si flash desteği bildiriyorsa uygulanır.
`set_microphone`, yayın mikrofon izniyle başlatılmışsa ses karelerini açıp kapatır.
Null camera ID Android'in bir sonraki açılabilir direct ID'ye geçmesini ister.
Kamera ID sayısal varsayılmaz.

Telefon mikrofonu etkinse auth sonrasında ayrıca şu konfigürasyon gönderilir:

```json
{"codec":"PCM_S16LE","sampleRateHz":48000,"channelCount":1,"bitsPerSample":16,"frameDurationMs":20}
```

Ses, aynı pinned TLS bağlantısında 20 ms'lik mono PCM frame'leri olarak taşınır.
Windows alıcısı OBS için sesi Opus/Ogg olarak `udp://127.0.0.1:5602` adresine
aktarır. Bu geçici MVP yolu WebRTC zaman damgalı A/V senkronu veya sistem sanal
mikrofonu sağlamaz.

Windows decoder kuyruğu örnek düşürürse veya video girdisi sürerken decode edilmiş
kareler 0,9 saniye ilerlemezse `request_keyframe` otomatik gönderilir. Kurtarma
isteği en az bir saniye aralıkla sınırlandırılır.

Telemetry gerçek sıcaklık tahmini taşımaz:

```json
{
  "batteryPercent":74,
  "charging":true,
  "thermalStatus":"MODERATE",
  "thermalHeadroom":0.62,
  "powerSaveMode":false,
  "encodedFrames":900,
  "droppedFrames":4,
  "reconnectAttempt":0
}
```

## Uyumluluk ve güvenlik

Header major uyuşmazlığı ve bilinmeyen frame type bağlantıyı reddeder. Bilinen
JSON mesajlarındaki yeni optional alanlar aynı major içinde yok sayılabilir;
required alan/semantik değişimi yeni major ister. Pairing nonce tek kullanımlıdır,
QR expiry kontrol edilir ve token karşılaştırması constant-time hash üzerinden
yapılır. Secret/token/frame içeriği loglanmaz.

## Bilinen transport sınırı

TCP paket kaybında video ve kontrol head-of-line bekleyebilir; PCP1 jitter buffer,
NACK/PLI veya congestion controller içermez. Mevcut bitrate/keyframe komutları
temel recovery sağlar. Hedef gecikme ve kayıplı Wi-Fi testleri karşılanmazsa aynı
wire modelleri WebRTC adapter'ına taşınacaktır.
