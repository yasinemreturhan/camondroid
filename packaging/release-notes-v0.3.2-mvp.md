# PhoneCam Pro v0.3.2 MVP

Bu fiziksel test adayı, Android encoder kareleri artarken Windows önizlemesinin
ilk karede kalması sorununa odaklanır.

## Değişiklikler

- Windows decoder ve opsiyonel OBS relay artık iki bağımsız, bounded pipe/channel
  üzerinden beslenir. OBS süreci kapanır veya yavaşlarsa Windows önizlemesini
  durduramaz.
- Ham H.264 girdisine FPS ve üretilmiş timestamp bilgisi verilir.
- FFmpeg probe bütçesi 32 bayttan 32 KiB'a çıkarıldı; SPS/PPS ve codec bilgisinin
  güvenilir okunması için 100 ms analiz penceresi eklendi.
- Decoder ve relay çıkışları hemen flush edilir.
- FFmpeg stderr artık tamamen atılmaz; son teknik hata kullanıcı arayüzündeki
  decoder hatası veya OBS uyarısına eklenir.
- Android yerel preview yüzeyi yayın sırasında bilinçli olarak gizlenir. Donmuş
  son kare yerine canlı görüntünün Windows'tan izlenmesi gerektiği açıklanır.
- Android sürümü `0.3.2-mvp`, version code `3` oldu.

## Test kurulumu

Bu sürümde **Windows ZIP'i de güncellemek zorunludur**:

1. Telefonda v0.3.2 APK'yı mevcut sürümün üzerine kurun.
2. Eski Windows PhoneCam uygulamasını kapatın.
3. v0.3.2 Windows ZIP'ini yeni bir klasöre tamamen çıkarın.
4. `PhoneCam.Pro.exe` dosyasını çalıştırın. Eşleştirme kaydı kullanıcı profilinde
   tutulduğu için normalde yeniden eşleştirme gerekmez.
5. Önce 720p30 ile yayın başlatın ve PC sağ alttaki kare sayacını izleyin.

Bu hâlâ imzasız bir MVP fiziksel test paketidir. Gerçek Windows sanal kamerası
henüz yoktur; OBS Media Source adresi `udp://127.0.0.1:5600` olarak kalır.
