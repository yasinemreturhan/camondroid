# Telekadraj

*Use your Android phone or iPhone as a low-latency webcam on Windows, with a native OBS source. [English summary](#english)*

Android telefonunu veya iPhone'unu Windows bilgisayarında kamera olarak kullan. OBS'te kendi kaynağı vardır; Zoom, Discord, Teams ve tarayıcılarda normal bir kamera gibi görünür. Görüntü yalnızca yerel ağında, şifreli gider. Hesap ve bulut yoktur.

![Telekadraj Windows uygulaması](docs/app.png)

**[İndir: telekadraj.yasinemreturhan.com](https://telekadraj.yasinemreturhan.com)**

> **Durum:** 1.3 deneme sürümüdür. Sahte kameralarla ve Android emülatöründe test edildi, gerçek telefonlarda henüz az denendi. Releases sayfasındaki 0.x paketleri eski uygulamaya (PhoneCam) aittir.

## Kurulum

1. Bilgisayarda [`Telekadraj-Setup.exe`](https://telekadraj.yasinemreturhan.com/Telekadraj-Setup.exe) dosyasını çalıştır. OBS eklentisi ve sanal kamera birlikte kurulur.
2. Telefonunu bilgisayarla aynı Wi-Fi ağına bağla.
3. Telekadraj'daki kodu okut:
   - **Android:** [`Telekadraj.apk`](https://telekadraj.yasinemreturhan.com/Telekadraj.apk) dosyasını kur, uygulamada **Kodu okut**'a dokun.
   - **iPhone / iPad:** Kamera uygulamasıyla okut, sayfayı Safari'de aç. "Bağlantı gizli değil" uyarısında **Ayrıntıları göster → bu web sitesini ziyaret et** seç, sonra **Kamerayı başlat**'a dokun.

Telefon bir kez eşleşir, sonra kendisi yeniden bağlanır. Aynı anda dört telefon bağlanabilir.

**OBS:** Kaynaklar → + → **Telekadraj**. Birden fazla telefon varsa kaynağın özelliklerinden kamerayı seç.
**Diğer uygulamalar:** kamera ayarından **Telekadraj 1** veya **Telekadraj 2** seç.
**Meet, Zoom ve Discord'da telefonun sesi:** Telekadraj'da **Mikrofon**'u aç ve bir kez **Mikrofonu Windows'a ekle**'ye bas. Sonra toplantıda mikrofon olarak **Telekadraj** seç. Bu adım Microsoft imzalı, açık kaynaklı [usbip-win2](https://github.com/vadimgrn/usbip-win2) sürücüsünü GitHub'dan indirip kurar. Kurulum sırasında USB aygıtların birkaç saniye kopar.

## En düşük gecikme için

- USB kablosu tak, telefonda USB internet paylaşımını aç ve Telekadraj'da o ağı seç. Wi-Fi kullanacaksan 5 GHz kullan, bilgisayarı kabloyla ağa bağla.
- 60 fps, 30 fps'den daha az gecikir.
- Ses ve görüntü OBS'te otomatik eşitlenir: Telekadraj kaynağı bilgisayara takılı mikrofonu da görüntü kadar geciktirir. Elle girdiğin eşitleme ofsetine dokunmaz. Kaynağın özelliklerinden kapatılabilir.

## Sınırlar

- iPhone'da yayın sırasında Safari açık ve ekran açık kalmalı. Android'de ekran kapanabilir.
- Telefon mikrofonunun OBS dışındaki uygulamalarda duyulması için bir kez usbip-win2 sürücüsü kurulur. Mikrofon yalnızca Telekadraj açıkken görünür.
- Kurulum dosyası kod imzalı değil, SmartScreen uyarı gösterebilir.

## Nasıl çalışır

```text
Telefon kamerası → donanım H.264 → WebRTC (UDP, DTLS-SRTP) → Telekadraj.exe → paylaşılan bellek → OBS eklentisi
                                                                                             ├→ sanal kamera
                                                                                             └→ sanal USB mikrofonu (usbip-win2)
```

| Klasör | İçerik |
|---|---|
| `android/` | Android uygulaması (Kotlin, Camera2, WebRTC) |
| `windows/Telekadraj/` | Windows uygulaması (.NET, WebView2). `ui/` masaüstü arayüzü, `web/` iPhone sayfası |
| `windows/native/` | OBS eklentisi, DirectShow sanal kamera, paylaşılan bellek düzeni |
| `windows/installer/` | Inno Setup kurulumu |
| `website/` | İndirme sayfası ve sunucuya yükleme betiği |
| `tests/` | Uçtan uca testler ve gecikme ölçümü |

QR kodu bağlantı adresini, uygulama her açıldığında yenilenen eşleştirme anahtarını ve bilgisayarın açık anahtarının özetini taşır. Android uygulaması bu özeti doğrulamadan bağlanmaz. Tarayıcı bunu yapamaz, bu yüzden iPhone'da sertifika uyarısı çıkar.

## Derleme

.NET 10 SDK, Visual Studio C++ araçları, OBS Studio, Inno Setup 6, Android SDK ve JDK 17+ gerekir. APK'yı imzalamak için `android/keystore.properties` dosyasına `storeFile`, `storePassword`, `keyAlias`, `keyPassword` yaz.

```powershell
.\build.ps1          # dist\Telekadraj-Setup.exe ve dist\Telekadraj.apk
```

```powershell
windows\native\build.ps1 -ObsSource build\obs-source -Tests
cd tests; npm install
node e2e.mjs         # bağlantı, gecikme, denetimler, dört telefon
node sync.mjs        # OBS kaydında ses ile görüntünün farkı
node apps.mjs        # OBS ve sanal kamera (yönetici terminali gerekir)
node mic.mjs ..\out\usbmic.exe   # sanal mikrofon (usbip-win2 sürücüsü gerekir, GitHub Actions'ta da çalışır)
node android.mjs     # bağlı emülatör veya telefon
```

## Lisans

Telekadraj [MIT lisansı](LICENSE) altındadır. OBS eklentisi (`windows/native/obs-plugin.c`) libobs'a bağlandığı için [GPL-2.0-or-later](LICENSES/GPL-2.0.txt) altındadır. Kullanılan diğer yazılımlar: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

## English

Telekadraj turns up to four phones into cameras on a Windows PC. Video travels over your local network with WebRTC (hardware H.264, encrypted) and reaches OBS through shared memory. In tests with simulated cameras, a 1080p picture appeared in OBS after about 50 ms. Real phones and Wi-Fi add to that.

- **Android:** native app that keeps streaming with the screen off.
- **iPhone / iPad:** no app needed, scan the code and use Safari.
- **OBS:** Sources → + → Telekadraj. Phone sound and PC microphones are aligned with the picture automatically.
- **Zoom, Discord, Teams, browsers:** choose "Telekadraj 1" or "Telekadraj 2". To use the phone microphone there, turn on Microphone in Telekadraj, press "Add microphone to Windows" once and choose "Telekadraj" as the microphone. This installs [usbip-win2](https://github.com/vadimgrn/usbip-win2), an open source driver signed by Microsoft.

The apps are in Turkish and English. Download 1.3 from [telekadraj.yasinemreturhan.com](https://telekadraj.yasinemreturhan.com). It has had little testing on physical phones so far. The 0.x releases contain the older app, PhoneCam.

Licensed under [MIT](LICENSE); the OBS plugin is [GPL-2.0-or-later](LICENSES/GPL-2.0.txt).
