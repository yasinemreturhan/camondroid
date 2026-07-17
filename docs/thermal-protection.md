# Termal koruma

## Veri kaynakları

- `PowerManager` thermal status (API 29+)
- thermal headroom (API 30+, 10 saniyeden sık değil; NaN desteklenmiyor demektir)
- batarya yüzdesi ve charging state
- power save mode
- stream FPS/drop/encoder restart ölçümleri

Celsius değeri türetilmez. OEM thermal status/headroom eşikleri karşılaştırılabilir
mutlak sıcaklık değildir.

## Politika

| Durum | Zorunlu eylem |
|---|---|
| NONE | kullanıcı profil üst sınırı |
| LIGHT | ağır filtreleri kapat; bitrate en çok %10 azalt |
| MODERATE | bitrate %25 azalt; 60→30 FPS; 4K→en çok 1440p; uyar |
| SEVERE | en çok 1080p30, gerekirse 720p30; HDR/filtre kapalı |
| CRITICAL | 720p15–24; grace timer ve yaklaşan stop bildirimi |
| EMERGENCY/SHUTDOWN | kamera+encoder derhal kapalı; kullanıcı yeniden başlatmalı |

Agresif politika eylemleri bir seviye erken uygular ancak Emergency davranışını
değiştirmez. Charging sırasında high-quality cap ayarı ve kritik batarya stop'u
policy input'udur. Yüzde 15 uyarı, yüzde 5 opsiyonel otomatik stop varsayılan açık
olur.

## Hysteresis

Düşürme derhal; yükseltme status en az 60 saniye daha düşük ve headroom trendi
stabil olduktan sonra tek kademe yapılır. Critical grace varsayılan 30 saniyedir;
status düşerse iptal olur. Emergency latch yalnız kullanıcı eylemiyle temizlenir.

Policy kapatılamaz. Maksimum oturum süresi kullanıcı ayarıdır; süre dolumu
kontrollü stop ve açık bildirim üretir.

## Testler

Saf policy testi her status, charging, batarya ve Standart/Agresif kombinasyonunu;
hysteresis testi fake monotonic clock ile yükseltme/düşürmeyi kapsar. Fiziksel
test 30/60/120 dakika profilleri ve şarjlı/şarjsız senaryoları içerir.
