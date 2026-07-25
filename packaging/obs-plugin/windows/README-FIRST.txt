PhoneCam Pro OBS Plugin - Windows x64 v0.1.0
================================================

Uyumluluk:
- OBS Studio 32.1.2 x64
- PhoneCam Pro Windows companion uygulamasi acik olmalidir.
- Bu paket imzasiz bir gelistirme/test paketidir.

Kurulum:
1. OBS Studio'yu tamamen kapatin.
2. ZIP'in tamamini normal bir klasore cikarin.
3. Install-PhoneCam-OBS.cmd dosyasina cift tiklayin.
4. Windows yonetici onayini kabul edin.
5. OBS'yi acin ve Kaynaklar > + > PhoneCam Pro secin.
6. Video portunu 5600, telefon mikrofonu aciksa ses portunu 5602 birakin.

Eklenti telefona dogrudan baglanmaz. QR eslestirme, sifreli telefon baglantisi
ve yeniden baglanma PhoneCam Pro Windows uygulamasinda kalir. Bu nedenle PhoneCam
Pro companion uygulamasini OBS ile birlikte acik tutun.

Kaldirma:
1. OBS'yi kapatin.
2. Su klasoru silin:
   C:\ProgramData\obs-studio\plugins\phonecam-pro

Sorun giderme:
- Kaynak listede yoksa OBS Yardim > Gunluk Dosyalari > Mevcut Gunlugu Goruntule
  ekraninda "phonecam-pro" arayin.
- Windows dosyayi engellediyse ZIP > Ozellikler > Engellemeyi Kaldir secenegini
  kullanip ZIP'i yeniden cikarin.
- OBS Safe Mode'da ucuncu taraf eklentileri kapatabilir; normal modda baslatin.
- Bu test paketi code-sign edilmemistir. Yalnizca projenin private release'inden
  gelen paketi kullanin ve SHA256SUMS.txt degerini kontrol edin.
