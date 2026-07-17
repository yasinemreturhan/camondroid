# USB transport

## Karar

Faz 7'nin üretim adayı USB tethering/RNDIS/NCM üzerinde aynı IP signaling,
kimlik ve versioned control/media transport adapter'ıdır. İlk spike mevcut PCP1,
üretim ölçümü gerekirse WebRTC kullanır; security ve media stack'i çoğaltılmaz.
Kullanıcı deneyimi/driver uyumluluğu fiziksel Windows/Android matrisiyle
doğrulanmadan kesin seçim sayılmaz.

ADB port forward yalnız geliştirici build'inde feature flag ile diagnostics
aracıdır. Release uygulaması ADB veya developer options istemez.

## AOA spike

Android Open Accessory alternatifi paralel spike'ta ölçülür. Windows accessory
host olur ve bulk endpoint'ten framed multiplex transport taşır. Handshake,
Windows driver davranışı, OEM accessory desteği, detach recovery ve throughput
ölçülür. AOA tek accessory sınırı ve host/power rolü ürün UX'ini etkiler.

## Ortak transport sözleşmesi

`ITransport` connect/accept, reliable control stream, datagram/media capability,
RTT/loss stats, close reason ve network-change event sağlar. USB kablo çıkışı
normal `TransportLost` event'idir; camera/encoder kaynakları policy'ye göre kısa
reconnect penceresinde tutulabilir, crash olmaz.

## Termal güvenlik

USB bağlı/charging, charge rate mevcutsa ve thermal trend policy input'udur.
Fast charging ismi tahmin edilmez. Severe durumda high-quality cap uygulanır ve
kullanıcı kablo/şarj önerisi alır; Emergency her durumda kapatır.

## Test matrisi

- Windows inbox RNDIS/NCM driver ve farklı USB-C kablolar
- Kablo çıkar/tak, PC sleep/resume, telefon USB mode değişimi
- 720p30/1080p30 throughput, RTT, packet loss ve 60 dakika thermal trend
- ADB kapalı temiz son kullanıcı makinesi
- Aynı eşleşme kimliğinin Wi-Fi↔USB transport geçişi

Android referansı: https://developer.android.com/develop/connectivity/usb/accessory
