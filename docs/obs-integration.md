# OBS entegrasyonu

## Mevcut MVP yolu

Windows alıcısı gelen Annex-B H.264'ü ikinci bir FFmpeg process'ine verir ve
copy-mode MPEG-TS'i `udp://127.0.0.1:5600` adresine yollar. OBS'de:

1. `Kaynaklar > Medya Kaynağı` eklenir.
2. `Yerel Dosya` kapatılır.
3. Girdi alanına `udp://127.0.0.1:5600` yazılır.

Telefon mikrofonu Android'de yayın başlamadan önce etkinleştirildiyse ikinci bir
`Medya Kaynağı` eklenir, `Yerel Dosya` kapatılır ve girdi alanına
`udp://127.0.0.1:5602` yazılır. Bu kaynak Windows tarafından Opus/Ogg üretilir.
OBS gerekirse kaynak özelliklerindeki ses gecikmesi ayarıyla fiziksel cihazda
ölçülen A/V farkına göre düzeltilmelidir.

Bu yalnız localhost çıkışıdır ve sistem webcam'i değildir. FFmpeg bulunamazsa
Windows UI açık hata gösterir. OBS çalışmıyorsa ana preview/pairing çalışabilir.
Video ve sesin ayrı UDP kaynakları olması nedeniyle bu MVP yolunda tam zaman
damgalı A/V senkronu garanti edilmez.

## Seviye 1 hedefi — sistem sanal kamerası

`PhoneCam Virtual Camera`, Windows 11 Media Foundation native modülü tamamlanınca
OBS `Video Capture Device` kaynağında görünür. Bu hedef mevcut MVP'de uygulanmış
sayılmaz. NV12 720p30/1080p30, placeholder, reconnect ve multi-consumer testleri
Faz 6 kabul kapısıdır.

## Seviye 2 hedefi

OBS 28+ WebSocket 5.x adapter'ı kullanıcı izniyle source/scene yönetebilir.
Credential Windows güvenli storage'da tutulmalı ve loglanmamalıdır. Native plugin
yalnız ölçülebilir gecikme/telemetri faydası varsa ayrı GPL uyumlu modüldür.
