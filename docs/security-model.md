# Güvenlik modeli

## Tehdit sınırı

Yerel ağ güvenilir sayılmaz. Pasif dinleme, sahte desktop, QR replay, çalınan
pairing dosyası ve izinsiz reconnect kapsamdadır. Kilidi açılmış telefonun veya
Windows kullanıcı hesabının tamamen ele geçirilmesi MVP sınırı dışındadır.

## Kullanıcı ve kamera sınırı

- Kamera yalnız görünür Activity'de izin sonrası `Webcam'i Başlat` ile açılır.
- Camera-type foreground service ve kalıcı bildirim kullanılır; boot auto-start yoktur.
- Kamera gizlilik göstergesi bastırılmaz; gizli kayıt ve internet relay yoktur.
- Kullanıcı stop ve Emergency/Shutdown stop reconnect'i devre dışı bırakır.

## Gerçekleştirilen QR bootstrap

Desktop üç dakikalık QR içinde yerel host/port, self-signed sertifika SHA-256 izi,
144-bit nonce, 256-bit tek kullanımlık secret ve expiry yayınlar. Telefon expiry'yi
kontrol eder ve TLS handshake'te sunulan sertifikayı exact fingerprint ile
sabitler. Desktop nonce+secret ikilisini constant-time karşılaştırıp yalnız bir
kez tüketir ve 256-bit random device token verir.

Sonraki bağlantıda telefon ID + token, yine pinned TLS içinde gönderilir. Desktop
plaintext token saklamaz; SHA-256 hash'ini Windows DPAPI CurrentUser ile korur.
Android pairing kaydı AES/GCM ile şifrelenir ve AES anahtarı Android Keystore'dadır.
Private TLS key Windows CurrentUser certificate store'dadır.

Bu model mutual client certificate veya PAKE değildir. QR'ı süresi içinde gören
kişi pairing başlatabilir; fiziksel QR gösterimi güven sınırıdır. Üretim güvenlik
incelemesinde PAKE/ECDH transcript doğrulaması ayrıca değerlendirilecektir.

## Oturum ve veri

TLS 1.2/1.3 dışı protokol açılmaz. Auth olmadan yalnız pair/auth frame'i kabul
edilir. Major version, frame magic/type ve 16 MiB payload sınırı JSON parse öncesi
doğrulanır. Kontrol ve medya aynı TLS stream'indedir; kamera ID opaque string'dir.

Ham video/ses, thumbnail, QR secret, device token, private key ve ağ parolası
loglanmaz. MVP'de kayıt özelliği yoktur.

## Test edilen kontroller

- Pairing nonce/secret tek kullanım ve hatalı secret'ın offer'ı tüketmemesi
- TLS üzerinden gerçek server pair → yeni bağlantıda token auth integration testi
- Protocol magic/version/type/payload uzunluğu ve Android/C# JSON wire names
- Token hash'i ve constant-time karşılaştırma kod yolu

## Açık güvenlik kapıları

- Eşleşmiş cihaz revoke için Windows UI ve aktif session invalidation
- Log redaction/diagnostics paketi canary testi
- Windows certificate lifecycle/rotation ve temiz makine ACL doğrulaması
- Harici güvenlik incelemesi, dependency/SBOM ve threat-model review
