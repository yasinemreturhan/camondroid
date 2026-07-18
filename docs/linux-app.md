# Linux masaüstü uygulaması

`PhoneCam.Pro.Linux`, Windows alıcısıyla aynı PCP1, QR eşleştirme, sertifika
sabitleme ve TLS katmanlarını kullanan .NET 8/Avalonia masaüstü alıcısıdır. Linux
uygulaması telefon görüntüsünü gösterir, telemetriyi izler ve OBS eklentisine
yalnız localhost üzerinden video/ses aktarır.

## Hazır Debian paketi

Yerel build çıktısındaki paketi Ubuntu/Debian üzerinde kurmak için:

```bash
sudo apt install ./PhoneCam-Pro-Linux-x64-v0.6.0-mvp.deb
```

Uygulamayı masaüstü menüsündeki **PhoneCam Pro** kısayolundan veya şu komutla
başlatın:

```bash
/opt/phonecam-pro/PhoneCam.Pro.Linux
```

Paket self-contained .NET runtime içerir. H.264 önizleme ve OBS relay için
dağıtımın `ffmpeg` paketini bağımlılık olarak kurar.

## İlk bağlantı

1. Telefonla Linux bilgisayarı aynı yerel ağa bağlayın.
2. Uygulamada telefonun erişebildiği Wi-Fi IPv4 adresini seçin/yazın.
3. Güvenlik duvarı kullanıyorsanız yalnız yerel alt ağa TCP 45820 izni verin.
4. Android uygulamasından ekrandaki tek kullanımlık QR kodu tarayın.
5. Eşleşme tamamlanınca Android'de kamerayı ve profili seçip yayını başlatın.

USB kablolu kullanımda Android sistem ayarından USB tethering'i açın, Linux
uygulamasında `Wi-Fi/USB adaptörlerini yenile` seçeneğine basın ve
`USB (tahmini)` olarak listelenen kablo adaptörünü seçin. Etiket interface adına
dayalıdır; QR üretmeden önce IP'yi doğrulayın.

Örneğin yerel ağınız `192.168.1.0/24` ise UFW kuralı:

```bash
sudo ufw allow from 192.168.1.0/24 to any port 45820 proto tcp
```

Linux ekranından kamera değiştirme, 90 derece döndürme/sıfırlama, yatay ayna,
torch, mikrofon, keyframe isteme ve güvenli durdurma komutları gönderilebilir.
OBS relay varsayılan olarak video için `127.0.0.1:5600`, ses için
`127.0.0.1:5602` kullanır.

## Kaynak koddan build

```bash
dotnet restore desktop-app/PhoneCam.Linux/PhoneCam.Linux.csproj
dotnet build desktop-app/PhoneCam.Linux/PhoneCam.Linux.csproj -c Release
dotnet run --project desktop-app/PhoneCam.Linux/PhoneCam.Linux.csproj -c Release
```

Debian paketi:

```bash
DOTNET_COMMAND=dotnet packaging/linux/build-deb.sh
```

## Güvenlik ve sınırlamalar

Linux kayıtları `~/.local/share/PhoneCam Pro` altında tutulur. Alıcı private key
dosyası ve yalnız hash içeren eşleştirme kaydı kullanıcıya özel `0600`, dizin
`0700` izniyle yazılır. Bu ilk Linux sürümü Secret Service/libsecret kullanmaz;
tam disk şifrelemesi önerilir.

Avalonia masaüstü Linux desteği X11'i doğrudan hedefler; Wayland oturumunda
XWayland gerekebilir. İlk paket x64 Ubuntu/Debian içindir. ARM64, Flatpak,
AppImage ve native Linux sanal kamera henüz paketlenmez. Fiziksel telefonla uzun
süreli Linux/OBS gecikme testi release kabul kapısıdır.
