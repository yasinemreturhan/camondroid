# OBS entegrasyonu

## Native PhoneCam Pro kaynağı

`obs-plugin/phonecam-pro`, OBS'de tek bir **PhoneCam Pro** kaynağı oluşturan
native C eklentisidir. Kaynak, masaüstü alıcısının localhost video ve ses
relay'lerini OBS'nin kendi FFmpeg decoder kaynaklarıyla birleştirir. Böylece iki
ayrı Media Source'u elle oluşturmak gerekmez.

Linux paketini sistem genelinde kurma:

```bash
sudo tar -xzf PhoneCam-Pro-OBS-Plugin-Linux-x64-v0.1.0.tar.gz -C /
```

Windows x64 geliştirme paketi OBS Studio 32.1.2 başlıkları ve portable
runtime'ındaki `obs.dll` ile derlenir. ZIP içindeki `Install-PhoneCam-OBS.cmd`,
eklenti klasörünü OBS'nin resmî sistem-geneli arama konumuna kurar:

```text
C:\ProgramData\obs-studio\plugins\phonecam-pro\
  bin\64bit\phonecam-pro.dll
  data\locale\...
```

Kurulumdan önce OBS tamamen kapatılmalıdır. Paket imzasız bir geliştirme build'i
olduğu için yalnız private proje çıktısı kullanılmalı ve SHA-256 doğrulanmalıdır.
Windows `LoadLibrary` smoke testi resmî OBS portable runtime'ıyla çalışır; gerçek
OBS render/ses testi yine fiziksel Windows kabul kapısıdır.

Kullanım:

1. PhoneCam Windows veya Linux alıcısını açıp telefon yayınını başlatın.
2. OBS'yi yeniden başlatın.
3. `Kaynaklar > + > PhoneCam Pro` seçin.
4. Varsayılan video portunu `5600`, mikrofon açıksa ses portunu `5602` bırakın.

Eklenti yalnız loopback adresini kabul eder. Telefonun pairing token'ını veya TLS
private key'ini OBS içinde tutmaz; eşleştirme, şifreleme, termal politika ve
yeniden bağlantı companion uygulamada kalır. Bu güvenlik sınırı nedeniyle v0.1
eklentisi companion uygulama kapalıyken telefona doğrudan bağlanmaz.

Kaynak OBS'nin custom-draw composite mekanizmasını kullanır. Ses ve video halen
companion tarafından ayrı localhost akışları olarak üretildiği için ölçülmüş A/V
offset gerekirse OBS sync offset ile düzeltilmelidir.

Kaynak koddan Linux build ve test:

```bash
packaging/obs-plugin/build-linux.sh
```

Linux üzerinde Windows x64 paketini tekrarlanabilir biçimde üretme:

```bash
sudo apt install gcc-mingw-w64-x86-64-posix mingw-w64-tools unzip zip
packaging/obs-plugin/build-windows-cross.sh
```

Betik resmî OBS 32.1.2 source ve portable paketlerini SHA-256 ile doğrular; PE
import/export kontrollerini yapar. Wine64 varsa `obs.dll` ve `phonecam-pro.dll`
için ek `LoadLibrary` smoke testi de çalışır.

Eklenti libobs ile linklendiği için eklenti modülü `GPL-2.0-or-later` olarak
tasarlanmıştır. Ana uygulamanın dağıtım lisansı ayrıca seçilecektir.

## Eklentisiz fallback yolu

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

## İleri OBS otomasyonu

OBS WebSocket 5.x adapter'ı kullanıcı izniyle source/scene yönetebilir. Telefon
telemetrisinin source properties/dock içinde gösterilmesi ve plugin'in PCP1'i
doğrudan sonlandırması sonraki ayrı güvenlik ve performans kapılarıdır.
