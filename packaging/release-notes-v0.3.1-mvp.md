# PhoneCam Pro v0.3.1 MVP

Bu düzeltme sürümü Android ve Windows arasındaki eşleştirmeyi engelleyen protokol
serileştirme hatasını giderir.

## Düzeltilenler

- Android artık `PairRequest`, `AuthRequest` ve video yapılandırmasındaki zorunlu
  varsayılan alanları (`version`, `codec`) JSON mesajına dahil eder.
- Windows'un eşleştirmeyi `version: 0` nedeniyle reddetmesine yol açan hata giderildi.
- Windows hata çerçeveleri Android'de genel mesaj yerine hata kodu ve açıklamasıyla gösterilir.
- Android eşleştirme hatası kamera önizlemesinin üstüne taşındı; kaydırmadan görünür.
- Android `versionCode` 2 ve `versionName` `0.3.1-mvp` oldu; v0.3.0 üzerine kurulabilir.

## Kurulum

1. `PhoneCam-Pro-Android-v0.3.1-mvp-debug.apk` dosyasını indirin ve mevcut
   PhoneCam Pro uygulamasının üzerine kurun.
2. Windows uygulamasını yeniden kurmanız gerekmez; ZIP, kolaylık için release'e
   yeniden eklenmiştir.
3. Windows uygulamasında **Yeni eşleştirme kodu** oluşturup üç dakika içinde tarayın.

Windows ekranındaki `Sunucu` adresi telefonun erişebildiği Wi-Fi IPv4 adresi
olmalıdır. Birden çok ağ adaptörü olan bilgisayarlarda yanlış IP seçimi bu
sürümün bilinen sınırlamasıdır.

APK debug anahtarıyla, Windows executable kod imzasızdır. Gerçek Windows sanal
kamera henüz yoktur; OBS Media Source girdisi `udp://127.0.0.1:5600` olarak kalır.
