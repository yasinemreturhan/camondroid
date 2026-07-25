# PhoneCam Pro

PhoneCam Pro, Android telefon kamerasını aynı yerel ağdaki Windows veya Linux
bilgisayara şifreli H.264 kaynak olarak aktaran modüler bir monorepodur.

> **Proje durumu:** Bu depo çalışan bir MVP doğrulama adayıdır; imzalı son kullanıcı
> ürünü değildir. Windows sistem sanal kamerası henüz yoktur. Native OBS kaynağı
> ve Linux alıcısı v0.6 geliştirme adayı olarak yerel build/test aşamasındadır.

## Hazır paketleri indirme

Kaynak kod derlemeden denemek için
[PhoneCam Pro v0.5.0 MVP indirme sayfasını](https://github.com/yasinemreturhan/camondroid/releases/tag/v0.5.0-mvp)
açın. Release altındaki dosyaları doğrudan da indirebilirsiniz:

- **Android:** [APK'yı indir](https://github.com/yasinemreturhan/camondroid/releases/download/v0.5.0-mvp/PhoneCam-Pro-Android-v0.5.0-mvp-debug.apk)
- **Windows x64:** [Portable ZIP'i indir](https://github.com/yasinemreturhan/camondroid/releases/download/v0.5.0-mvp/PhoneCam-Pro-Windows-x64-v0.5.0-mvp.zip)
- **Doğrulama:** [SHA256SUMS.txt](https://github.com/yasinemreturhan/camondroid/releases/download/v0.5.0-mvp/SHA256SUMS.txt)

Android'de APK'yı indirip açın ve yalnız kullandığınız tarayıcı/dosya yöneticisi
için “Bilinmeyen uygulama yükleme” izni verin. Bu bir test APK'sıdır ve Android
debug anahtarıyla imzalanmıştır; mağaza/üretim imzası değildir.

Windows'ta ZIP'i tamamen bir klasöre çıkarın, içindeki `Install-FFmpeg.cmd`
dosyasını bir kez çalıştırın ve ardından `PhoneCam.Pro.exe` dosyasını açın.
Paket self-contained olduğundan .NET kurmanız gerekmez. Kod imzası henüz
olmadığı için SmartScreen uyarı gösterebilir; çalıştırmadan önce paketi
`SHA256SUMS.txt` ile doğrulayın.

```powershell
Get-FileHash .\PhoneCam-Pro-Windows-x64-v0.5.0-mvp.zip -Algorithm SHA256
Get-FileHash .\PhoneCam-Pro-Android-v0.5.0-mvp-debug.apk -Algorithm SHA256
```

> Bu MVP test yayını gerçek Windows sanal kamerası içermez. OBS'de
> `udp://127.0.0.1:5600` Media Source yöntemi kullanılır. Ayrıntılar aşağıdaki
> [OBS Studio kurulumu](#obs-studio-kurulumu) bölümündedir.

v0.5.0 GitHub release yalnız Android ve Windows paketlerini içerir. Linux `.deb`
ve native OBS eklentisi bu çalışma ağacında v0.6 adayıdır; henüz GitHub release'e
yüklenmiş değildir.

## İçindekiler

- [Hazır paketleri indirme](#hazır-paketleri-indirme)
- [Çalışan özellikler](#çalışan-özellikler)
- [Sistem gereksinimleri](#sistem-gereksinimleri)
- [Depoyu indirme](#depoyu-indirme)
- [Android uygulamasını kurma](#android-uygulamasını-kurma)
- [Windows uygulamasını kurma](#windows-uygulamasını-kurma)
- [Linux uygulamasını kurma](#linux-uygulamasını-kurma)
- [İlk eşleştirme ve yayın](#ilk-eşleştirme-ve-yayın)
- [OBS Studio kurulumu](#obs-studio-kurulumu)
- [Test kontrol listesi](#test-kontrol-listesi)
- [Sorun giderme](#sorun-giderme)
- [Güvenlik ve veri saklama](#güvenlik-ve-veri-saklama)
- [Geliştirici komutları](#geliştirici-komutları)
- [Bilinen sınırlamalar](#bilinen-sınırlamalar)

## Çalışan özellikler

- Camera2 ile doğrudan, mantıksal ve fiziksel lens keşfi
- Gerçekten açılabilen kamera ID'lerini probe ederek doğrulama
- Capability filtreli 1280×720 ve 1920×1080, 30/60 FPS profilleri
- Surface tabanlı donanımsal H.264 MediaCodec encoder
- Decoder donması/kuyruk kaybı algılama ve otomatik keyframe kurtarması
- Havuzlanmış decoder tamponları ve ekran yenilemesiyle eşzamanlı son-kare sunumu
- Decode/ekran FPS ile UI birleştirme ve decoder kaybı sayaçları
- Windows/OBS tarafında 0/90/180/270 derece görüntü döndürme
- Windows/OBS yatay ayna kontrolü
- Destekleyen aktif Camera2 lensinde Windows'tan torch/flaş kontrolü
- İsteğe bağlı 48 kHz mono telefon mikrofonu, AEC/NS/AGC ve OBS Opus ses çıkışı
- Kullanıcı başlatmalı camera foreground service ve kalıcı bildirim
- Ekran kapandıktan sonra kontrollü yayın modeli
- Thermal status/headroom, batarya ve şarj telemetrisi
- Bitrate/çözünürlük düşürme, Critical grace ve Emergency güvenli durdurma
- QR ile tek kullanımlık eşleştirme ve sertifika sabitlemeli TLS 1.2/1.3
- Android Keystore, Windows DPAPI ve Linux kullanıcı-izinli eşleştirme kaydı
- 1/2/5/10/30 saniyelik otomatik yeniden bağlantı
- .NET 8 WPF Windows önizlemesi ve telemetri paneli
- .NET 8/Avalonia Linux önizlemesi, telemetri ve kamera kontrolleri
- OBS için `udp://127.0.0.1:5600` yerel MPEG-TS Media Source çıkışı
- Video ve sesi tek kaynakta birleştiren native `PhoneCam Pro` OBS eklentisi
- Wi-Fi/USB tethering adaptör seçimi; ADB gerektirmeyen kablolu IP bağlantısı

## Sistem gereksinimleri

### Android telefon

- Android 10 / API 29 veya üzeri
- Camera2 destekli en az bir kamera
- Aynı yerel ağa bağlanabilen Wi-Fi
- İlk kurulum için yaklaşık 100 MB boş alan

Android Studio ile build alınacaksa:

- [Android Studio](https://developer.android.com/studio/install)
- JDK 17
- Android SDK Platform 35
- Android SDK Build Tools 35.x
- Android SDK Platform Tools (`adb`, yalnız kurulum/test için)

Android Studio Setup Wizard gerekli SDK bileşenlerini kurabilir. Uygulamanın
normal Wi-Fi yayını ADB veya geliştirici seçeneklerine bağlı değildir.

### Windows bilgisayar

- Windows 10 veya Windows 11, x64
- [FFmpeg](https://ffmpeg.org/download.html)
- OBS kullanılacaksa [OBS Studio](https://obsproject.com/download)

Hazır Windows release paketi self-contained'dır; .NET veya Git kurulumu istemez.
Kaynak koddan build almak için ayrıca Git ve
[.NET 8 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/8.0) gerekir.
Depo .NET SDK `8.0.422` feature bandını kullanır ve daha yeni uyumlu 8.0 patch
sürümüne izin verir.

### Linux bilgisayar

- x64 Ubuntu/Debian (ilk paket hedefi)
- X11 veya Wayland üzerinde XWayland
- FFmpeg ve OBS kullanılacaksa OBS Studio

Hazır Debian paketi self-contained .NET runtime içerir. Kaynak koddan build için
.NET 8 SDK gerekir.

## Depoyu indirme

PowerShell veya Terminal açın:

```powershell
git clone https://github.com/yasinemreturhan/camondroid.git
cd camondroid
```

Mevcut kopyayı güncellemek için:

```powershell
git pull --ff-only
```

## Android uygulamasını kurma

### Yöntem A — Android Studio

1. Android Studio'yu açın.
2. `Open` seçip deponun `android-app` klasörünü açın.
3. Gradle Sync işleminin bitmesini bekleyin.
4. SDK Manager içinde Android SDK Platform 35 ve Build Tools 35'in kurulu olduğunu
   doğrulayın.
5. Telefonu USB ile bağlayın ve Android geliştirici seçeneklerinde `USB debugging`
   özelliğini yalnız kurulum için açın.
6. Android Studio cihaz listesinden telefonu seçip `Run app` çalıştırın.

### Yöntem B — Komut satırıyla APK üretme

Windows PowerShell:

```powershell
cd android-app
$env:JAVA_HOME = "C:\Program Files\Android\Android Studio\jbr"
$env:ANDROID_HOME = "$env:LOCALAPPDATA\Android\Sdk"
$env:ANDROID_SDK_ROOT = $env:ANDROID_HOME
.\gradlew.bat test lint assembleDebug
```

Linux/macOS:

```bash
cd android-app
export JAVA_HOME=/path/to/jdk-17
export ANDROID_HOME="$HOME/Android/Sdk"
export ANDROID_SDK_ROOT="$ANDROID_HOME"
./gradlew test lint assembleDebug
```

Başarılı build sonunda APK burada oluşur:

```text
android-app/app/build/outputs/apk/debug/app-debug.apk
```

ADB ile yükleme:

```powershell
adb devices
adb install -r app\build\outputs\apk\debug\app-debug.apk
```

ADB kullanmak istemiyorsanız APK'yı telefona kopyalayıp dosya yöneticisinden
açabilirsiniz. Android ilgili dosya yöneticisi için “bilinmeyen uygulama yükleme”
izni isteyebilir. Test bittikten sonra bu izni tekrar kapatabilirsiniz.

### Android ilk açılışı

1. PhoneCam Pro'yu açın.
2. Kamera iznini verin.
3. Android 13+ cihazlarda yayın bildirimi için bildirim iznini verin.
4. Kamera taramasının bitmesini bekleyin.
5. Listede yalnız `AVAILABLE` görünen ve doğrulanmış profili bulunan kameraları
   seçin.

Mikrofon varsayılan olarak kapalıdır. Android ekranında `Telefon mikrofonu`
seçeneğini açarsanız `RECORD_AUDIO` izni istenir. İzni reddederseniz video
uygulaması çalışmaya devam eder.

## Windows uygulamasını kurma

Hazır paketi kullanıyorsanız [Hazır paketleri indirme](#hazır-paketleri-indirme)
bölümündeki ZIP'i çıkarıp içindeki yönergeleri uygulamanız yeterlidir. Aşağıdaki
adımlar yalnız kaynak koddan build almak isteyen geliştiriciler içindir.

### 1. .NET kurulumunu doğrulama

```powershell
dotnet --info
```

Çıktıda .NET SDK 8.0.x görünmelidir.

### 2. FFmpeg kurulumu

FFmpeg Windows build'ini indirin ve aşağıdaki seçeneklerden birini uygulayın:

**Seçenek A — PATH:** `ffmpeg.exe` bulunan `bin` klasörünü kullanıcı `PATH`
değişkenine ekleyin. Yeni PowerShell açıp doğrulayın:

```powershell
ffmpeg -version
```

**Seçenek B — uygulamayla birlikte:** Windows uygulamasının yanında şu dizini
oluşturun:

```text
ffmpeg/ffmpeg.exe
```

Kaynak koddan Debug çalıştırmada tam konum:

```text
desktop-app/PhoneCam.App/bin/Debug/net8.0-windows/ffmpeg/ffmpeg.exe
```

FFmpeg binary'si lisans nedeniyle bu depoda paketlenmez. Kullandığınız build'in
LGPL/GPL seçeneklerini kendi dağıtımınız için inceleyin.

### 3. Windows çözümünü build etme

Depo kökünden:

```powershell
cd desktop-app
dotnet restore PhoneCam.Pro.sln
dotnet build PhoneCam.Pro.sln -c Debug
dotnet test PhoneCam.Pro.sln -c Debug --no-build
```

### 4. Windows uygulamasını çalıştırma

```powershell
dotnet run --project PhoneCam.App\PhoneCam.App.csproj -c Debug
```

Alternatif olarak build çıktısındaki `PhoneCam.Pro.exe` dosyasını açın:

```text
desktop-app/PhoneCam.App/bin/Debug/net8.0-windows/PhoneCam.Pro.exe
```

İlk açılışta Windows Defender Firewall sorarsa yalnız `Private networks` için
izin verin. Uygulama telefon bağlantısı için TCP `45820` portunu dinler. Public
network erişimi gerekli değildir.

### Release klasörü üretme

Self-contained Windows x64 paketi:

```powershell
dotnet publish PhoneCam.App\PhoneCam.App.csproj `
  -c Release `
  -r win-x64 `
  --self-contained true `
  -o ..\artifacts\phonecam-pro-win-x64
```

Bu çıktı hedef bilgisayarda .NET Runtime istemez fakat boyutu belirgin biçimde
büyüktür. FFmpeg ayrıca kurulmalı veya `ffmpeg/ffmpeg.exe` olarak eklenmelidir.

## Linux uygulamasını kurma

Yerel v0.6 paketini Ubuntu/Debian üzerinde kurun:

```bash
sudo apt install ./artifacts/linux/PhoneCam-Pro-Linux-x64-v0.6.0-mvp.deb
```

Ardından masaüstü menüsünden **PhoneCam Pro** uygulamasını açın. Kaynak koddan
çalıştırmak veya paketi yeniden üretmek için:

```bash
dotnet run --project desktop-app/PhoneCam.Linux/PhoneCam.Linux.csproj -c Release
DOTNET_COMMAND=dotnet packaging/linux/build-deb.sh
```

İlk bağlantıda ekrandaki advertised IPv4 alanının telefonun erişebildiği Wi-Fi
adresini gösterdiğini doğrulayın. TCP 45820 yalnız yerel alt ağa açılmalıdır.
Ayrıntılı kurulum ve güvenlik notları: [Linux uygulaması](docs/linux-app.md).

## İlk eşleştirme ve yayın

1. Telefon ve bilgisayarı aynı Wi-Fi ağına bağlayın.
2. VPN'i geçici olarak kapatın. Guest Wi-Fi/client isolation kullanılan ağlarda
   cihazlar birbirini göremeyebilir.
3. Windows veya Linux'ta PhoneCam Pro'yu başlatın.
4. Eşleştirme panelinde QR kod ve bilgisayarın yerel IP adresi görünür.
5. Android uygulamasında `QR ile eşleştir` düğmesine dokunun.
6. Masaüstü ekranındaki QR kodu tarayın. Kod üç dakika geçerli ve tek kullanımlıdır.
7. Android'de bilgisayar adı `Eşleşti` olarak görünmelidir.
8. Kullanılacak kamerayı ve 720p veya 1080p profili seçin. 60 FPS yalnız kamera
   ile donanımsal encoder birlikte destekliyorsa gösterilir; ilk testte 30 FPS
   kullanın.
9. `Webcam'i başlat` düğmesine dokunun.
10. Android foreground-service bildiriminin göründüğünü doğrulayın.
11. Masaüstü orta panelinde canlı görüntü ve sağ panelde batarya/termal telemetri
    görünmelidir.

Yayın başladıktan sonra Android'deki `Ekranı kapat` düğmesi güvenli kullanım
bilgisini gösterir. Android uygulamaların ekranı doğrudan kilitlemesine izin
vermediği için ekranı fiziksel güç tuşuyla kapatın. Bildirim görünür kalır.

Kamera değiştirmek için Android kamera listesini veya masaüstündeki `Kamera
değiştir` düğmesini kullanabilirsiniz. Geçiş sırasında bağlantı yeniden kurulur
ve son görüntü kısa süre korunabilir.

Telefon yan tutulduğunda masaüstündeki `90° saat yönünde çevir` düğmesine görüntü
düzelene kadar basın; `Döndürmeyi sıfırla` ile 0 dereceye dönün. Bu dönüş OBS
çıkışına da uygulanır. `Flaşı aç` yalnız aktif lens Camera2 üzerinden torch
destekliyorsa çalışır; ön kamera gibi desteklenmeyen lenslerde açıklayıcı hata
gösterilir.

`Yatay ayna` düğmesi masaüstü ve gerçek OBS video çıkışını birlikte etkiler.
Telefon mikrofonu kullanılacaksa Android'de yayın başlamadan önce etkinleştirin;
yayın sırasında Windows veya Android bildiriminden sessize alabilirsiniz.

### USB kabloyla bağlanma

1. Data destekli USB kablosunu takın.
2. Android uygulamasında `USB tethering ayarını aç` düğmesine basıp sistem
   ayarından USB tethering'i etkinleştirin.
3. Windows/Linux uygulamasında `Wi-Fi/USB adaptörlerini yenile` düğmesine basın.
4. `USB (tahmini)` satırındaki IP'yi doğrulayıp seçin ve yeni QR'ı tarayın.

Bu yol ADB veya geliştirici seçenekleri istemez. İlk sürüm mevcut güvenli
TLS/TCP transport'u USB ağı üzerinden taşır; WebRTC geçiş planı
[transport-evolution.md](docs/transport-evolution.md) belgesindedir.

## OBS Studio kurulumu

Önerilen v0.6 yolu native eklentidir:

1. PhoneCam Windows/Linux önizlemesinde görüntünün geldiğini doğrulayın.
2. Windows x64'te OBS 32.1.2 paketinin ZIP'ini tamamen çıkarın, OBS'yi kapatın ve
   `Install-PhoneCam-OBS.cmd` dosyasını çalıştırın. Eklenti şu konuma kurulur:

   ```text
   C:\ProgramData\obs-studio\plugins\phonecam-pro
   ```

3. Linux'ta eklenti paketini kurun:

   ```bash
   sudo tar -xzf artifacts/obs-plugin-linux/PhoneCam-Pro-OBS-Plugin-Linux-x64-v0.1.0.tar.gz -C /
   ```

4. OBS'yi yeniden başlatıp `Kaynaklar > + > PhoneCam Pro` seçin.
5. Video `5600`, ses `5602` varsayılanlarını kullanın.

Eklenti pairing/TLS işlemini kendi içinde tekrarlamaz; güvenli companion alıcısı
açık olmalıdır. Windows paketi imzasız geliştirme build'idir ve OBS 32.1.2 x64
için hazırlanmıştır. Eklenti yoksa aşağıdaki Media Source fallback'i kullanılabilir:

1. Önce PhoneCam önizlemesinde görüntünün geldiğini doğrulayın.
2. OBS Studio'yu açın.
3. `Sources / Kaynaklar` alanında `+` düğmesine basın.
4. `Media Source / Medya Kaynağı` seçin.
5. Yeni kaynağa örneğin `PhoneCam Pro` adını verin.
6. `Local File / Yerel Dosya` seçimini kapatın.
7. `Input / Girdi` alanına şunu yazın:

   ```text
   udp://127.0.0.1:5600
   ```

8. Ayarları onaylayın. Gerekirse masaüstü uygulamasında `Keyframe iste` düğmesine
   basın.

Telefon mikrofonu için ikinci bir `Media Source / Medya Kaynağı` oluşturun,
`Local File / Yerel Dosya` seçimini kapatın ve Girdi alanına şunu yazın:

```text
udp://127.0.0.1:5602
```

Bu ikinci kaynağın görüntüsünü kullanmayın; yalnız ses kaynağıdır. Video ve ses
bu MVP'de ayrı OBS kaynakları olduğundan tam timestamp tabanlı A/V senkronu henüz
garanti edilmez.

Bu yöntem yalnız aynı bilgisayardaki OBS'ye görüntü verir. Henüz `Video Capture
Device` listesinde görünen bir Windows sanal kamera değildir.

## Test kontrol listesi

İlk fiziksel testte sırayla ilerleyin:

- [ ] QR eşleştirme yalnız bir kez kabul ediliyor.
- [ ] 720p30 Windows önizlemesi en az 5 dakika stabil çalışıyor.
- [ ] 1080p30 desteklenen kamerada açılıyor.
- [ ] Listeleniyorsa 720p60 ve 1080p60 gerçek kare sayacıyla stabil çalışıyor.
- [ ] Windows'ta 90/180/270 derece dönüş hem önizlemeye hem OBS'ye uygulanıyor.
- [ ] Yatay ayna hem önizlemeye hem OBS video kaynağına uygulanıyor.
- [ ] Torch destekli arka kamerada flaş aç/kapat çalışıyor; ön kamerada güvenli hata veriyor.
- [ ] Telefon mikrofonu açıldığında ses seviyesi değişiyor ve OBS `:5602` kaynağında duyuluyor.
- [ ] Mikrofon izni reddedildiğinde video yayını çalışmaya devam ediyor.
- [ ] Ön ve arka kamera geçişinde iki uygulama da çökmüyor.
- [ ] Android ekranı kapatıldığında yayın en az 5 dakika sürüyor.
- [ ] Wi-Fi 10 saniye kapatılıp açıldığında akış otomatik geri geliyor.
- [ ] Android bildiriminin `Durdur` ve `Kamera değiştir` eylemleri çalışıyor.
- [ ] OBS Media Source görüntüyü alıyor.
- [ ] Windows telemetrisinde batarya, şarj ve termal durum güncelleniyor.
- [ ] Telefon ısındığında bitrate/kalite düşüyor; Emergency durumunda yayın duruyor.

Test sonucu verirken telefon modeli, Android sürümü, Windows sürümü, seçilen
kamera/profil, Wi-Fi tipi ve hata mesajını kaydedin. Ham video veya pairing
secret'ı loglamayın.

## Sorun giderme

### QR taranıyor fakat eşleşme olmuyor

- QR üç dakikadan eskiyse Windows'ta `Yeni eşleştirme kodu` oluşturun.
- Telefon ve bilgisayarın aynı alt ağda olduğunu kontrol edin.
- VPN, Hyper-V, Docker veya sanal ağ adaptörlerini geçici kapatın; QR'da yanlış
  adaptör IP'si seçilmiş olabilir.
- Windows Firewall'da PhoneCam Pro'ya Private Network izni verin.
- Router'da AP/client isolation veya guest network kullanmayın.

### “FFmpeg bulunamadı” hatası

- `ffmpeg -version` komutunu yeni bir PowerShell penceresinde çalıştırın.
- PATH kullanmıyorsanız `ffmpeg.exe` dosyasını uygulamanın yanındaki
  `ffmpeg/ffmpeg.exe` konumuna yerleştirin.
- Uygulamayı FFmpeg kurulumundan sonra yeniden başlatın.

### Windows önizlemesi siyah veya donmuş

- Alt çubuktaki `decoder kuyruk kaybı` sayısını izleyin. Uygulama kayıp veya
  decoder durması algıladığında otomatik keyframe ister.
- Otomatik kurtarma yetmezse `Keyframe iste` düğmesine basın.
- Önce 720p30 ile deneyin.
- 60 FPS donuyorsa Wi-Fi/PC yükünü ayırmak için aynı lensi 30 FPS deneyin.
- `decode FPS` hedefe yakın fakat `ekran FPS` düşükse sorun ağdan çok Windows
  çizim/PC yüküdür. `decoder kaybı` artıyorsa decoder/ağ hattını raporlayın.
- Android'de yayını durdurup yeniden başlatın.
- Başka bir uygulamanın telefon kamerasını kullanmadığını kontrol edin.
- Windows durum çubuğundaki decoder/bağlantı hatasını kaydedin.

### Ekran kapanınca yayın duruyor

- Foreground-service bildiriminin yayın başlamadan önce göründüğünü doğrulayın.
- Telefon üreticisinin pil ayarlarında yalnız PhoneCam Pro için arka plan
  kısıtlamasını gözden geçirin; tüm sistem optimizasyonlarını kapatmayın.
- Xiaomi/HyperOS, Oppo, Vivo ve bazı Samsung sürümleri ek OEM testi gerektirir.

### Telefon aşırı ısınma nedeniyle durdu

Bu beklenen güvenlik davranışıdır. Telefonu serinletin, mümkünse şarjdan çıkarın
ve kullanıcı olarak yeniden başlatın. Termal koruma tamamen kapatılamaz.

### Eşleştirmeyi sıfırlama

Android uygulamasında `Eşleşmeyi sil` seçin. Windows pairing kaydını da tamamen
sıfırlamak gerekirse uygulamayı kapatıp şu klasörü silin:

```text
%LOCALAPPDATA%\PhoneCam Pro
```

Desktop TLS sertifikasını da kaldırmak için `certmgr.msc` açıp `Personal >
Certificates` altında `PhoneCam Pro Local Receiver` sertifikasını silin. Sonraki
açılışta yeni identity ve QR oluşturulur.

## Güvenlik ve veri saklama

- QR secret kısa ömürlü ve tek kullanımlıdır.
- Telefon desktop TLS sertifikasını SHA-256 fingerprint ile sabitler.
- Android pairing token'ı Android Keystore destekli AES-GCM ile şifrelenir.
- Windows plaintext token yerine SHA-256 hash saklar; dosya DPAPI CurrentUser ile
  korunur.
- Video, token, QR secret, private key ve ağ parolası loglanmaz.
- İnternet relay ve bulut hesabı yoktur; trafik varsayılan olarak yerel ağdadır.
- Android uygulaması kaldırıldığında uygulama verisi ve Keystore anahtarı silinir.

Ayrıntılı model: [docs/security-model.md](docs/security-model.md).

## Geliştirici komutları

Android tam doğrulama:

```bash
cd android-app
./gradlew test lint assembleDebug
```

Masaüstü tam doğrulama:

```powershell
cd desktop-app
dotnet restore PhoneCam.Pro.sln
dotnet build PhoneCam.Pro.sln -c Debug
dotnet test PhoneCam.Pro.sln -c Debug --no-build
```

Linux paketi ve OBS eklentisi:

```bash
DOTNET_COMMAND=dotnet packaging/linux/build-deb.sh
packaging/obs-plugin/build-linux.sh
```

Android application ID `android-app/gradle.properties` içindeki
`phonecam.applicationId` ile; Windows assembly adı `PhoneCamAssemblyName` MSBuild
property'siyle değiştirilebilir.

## Depo yapısı

```text
android-app/
  app/                                  Android composition root
  core/common/                          domain modelleri ve thermal policy
  core/media/                           Camera2 ve MediaCodec
  core/network/                         PCP1 framing ve pinned TLS
  core/security/                        Android Keystore pairing kaydı
  core/telemetry/                       power/battery adapter'ı
  feature/camera/                       Compose UI
  service/camera-foreground-service/    yayın orchestration

desktop-app/
  PhoneCam.App/                         WPF uygulaması
  PhoneCam.Linux/                       Avalonia Linux uygulaması
  PhoneCam.Core/                        protocol modelleri
  PhoneCam.Network/                     TLS receiver ve pairing
  PhoneCam.Media/                       FFmpeg decode/OBS relay
  PhoneCam.Security/                    certificate/DPAPI
  PhoneCam.Obs/                         OBS MVP adapter bilgisi
  PhoneCam.Tests/                       xUnit testleri

obs-plugin/phonecam-pro/                native libobs kaynağı
packaging/linux/                        Debian paketleme
packaging/obs-plugin/                   Linux/Windows eklenti paketleme

protocol/                               şema ve test vektörleri
docs/                                   mimari ve ürün belgeleri
```

## Bilinen sınırlamalar

- mDNS cihaz listesi henüz yoktur; ilk bağlantı QR endpoint'iyle yapılır.
- MVP transport TLS/TCP'dir; WebRTC jitter/NACK/congestion control henüz yoktur.
- FFmpeg zorunlu harici runtime dependency'dir.
- Gerçek Windows Media Foundation sanal kamerası implement edilmedi.
- Native OBS eklentisi video/sesi tek source altında toplar ama companion
  uygulamaya bağlıdır; tam A/V senkronu ve sistem sanal mikrofonu henüz yoktur.
  Manuel kontroller, direct AOA USB, installer signing ve otomatik
  güncelleme de bu MVP'de bulunmaz.
- Gecikme ve uzun kullanım hedefleri fiziksel cihaz matrisiyle doğrulanmamıştır.

Tam liste: [docs/known-limitations.md](docs/known-limitations.md).

## Belgeler

- [Teknik keşif](docs/technical-discovery.md)
- [Mimari](docs/architecture.md)
- [PCP1 protokolü](docs/protocol.md)
- [Termal koruma](docs/thermal-protection.md)
- [Windows sanal kamera planı](docs/virtual-camera.md)
- [OBS entegrasyonu](docs/obs-integration.md)
- [Linux uygulaması](docs/linux-app.md)
- [Transport evrimi](docs/transport-evolution.md)
- [iOS uygulanabilirliği](docs/ios-feasibility.md)
- [Çoklu kamera mimarisi](docs/multi-camera.md)
- [Test stratejisi](docs/testing-strategy.md)
- [Faz 3–5 MVP raporu](docs/reports/phase-3-5-mvp.md)

## Lisans

Proje ana dağıtım lisansı henüz seçilmedi. MVP paketleri yalnız test amaçlı, imzasız
bir ön sürümdür. AndroidX/Kotlin/QRCoder lisans bildirimleri, codec/patent
incelemesi, SBOM ve üretim signing tamamlanmadan production release
üretilmemelidir. FFmpeg binary'si dağıtım paketine dahil değildir.
