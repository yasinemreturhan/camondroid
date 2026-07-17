PHONECAM PRO v0.3.1 MVP - WINDOWS x64
====================================

Bu paket .NET gerektirmeyen self-contained test surumudur. Kurulum programi
degildir; ZIP dosyasini tamamen bir klasore cikarin ve PhoneCam.Pro.exe'yi
calistirin.

ONCE FFMPEG'I KURUN
-------------------

Canli onizleme ve OBS aktarimi FFmpeg gerektirir. FFmpeg bu ZIP'e lisans
nedeniyle eklenmemistir.

Kolay yol:
1. Install-FFmpeg.cmd dosyasina cift tiklayin.
2. Windows Package Manager sorularini onaylayin.
3. PhoneCam.Pro.exe'yi calistirin.

Alternatif:
- https://ffmpeg.org/download.html adresinden bir Windows build'i kurup
  ffmpeg.exe'yi PATH'e ekleyin; veya
- ffmpeg.exe'yi PhoneCam.Pro.exe'nin yanindaki ffmpeg\ffmpeg.exe konumuna koyun.

GUVENLIK UYARISI
----------------

Bu MVP test paketi kod imzali degildir. Windows SmartScreen uyari gosterebilir.
Yalniz GitHub projesinin resmi release sayfasindan indirdiginiz ve SHA256SUMS.txt
ile dogruladiginiz paketi calistirin.

MEVCUT SINIRLAMA
----------------

Bu surum Windows'a sistem sanal kamerasi kaydetmez. OBS'de Media Source ekleyip
girdi olarak udp://127.0.0.1:5600 kullanin. Once PhoneCam Pro onizlemesinde
goruntunun geldigini dogrulayin.

Tam kurulum ve eslestirme kilavuzu:
https://github.com/yasinemreturhan/camondroid#hazir-paketleri-indirme
