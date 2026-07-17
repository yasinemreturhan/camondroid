# PhoneCam Pro v0.5.0 MVP

Bu fiziksel test sürümü Windows önizlemesindeki mikro takılmayı azaltan render
hattını, isteğe bağlı telefon mikrofonunu ve yatay ayna kontrolünü ekler.

## Video akıcılığı

- Her 1080p kare için büyük managed dizi oluşturmak yerine `ArrayPool` tamponları
  kullanılır; sürekli büyük nesne/GC baskısı azaltıldı.
- Decoder her kare için Dispatcher işi üretmez. WPF ekran yenilemesinde yalnız en
  güncel tamamlanmış kare sunulur; gecikmiş kareler birikmez.
- Canlı önizlemede yüksek kaliteli yeniden örnekleme yerine düşük maliyetli gerçek
  zamanlı ölçekleme kullanılır.
- FFmpeg stdin için kare başına gereksiz flush kaldırıldı.
- Android ağ video kuyruğu 60 kareden 8 kareye indirildi; ağ takılınca 1–2 saniye
  eski görüntünün sonradan oynatılması önlenir. Kuyruk düşüşü encoder keyframe
  kurtarmasını tetikler.
- Windows alt çubuğu saniyelik `decode FPS`, `ekran FPS`, `UI birleştirilen` ve
  gerçek `decoder kaybı` sayaçlarını ayrı gösterir.

## Mikrofon ve görüntü kontrolleri

- Android'de isteğe bağlı `RECORD_AUDIO` izni ve dinamik camera/microphone
  foreground-service türü eklendi. İzin reddedilirse video çalışmaya devam eder.
- Telefon sesi 48 kHz mono PCM16, 20 ms bloklarla güvenli mevcut TLS bağlantısından
  taşınır. Platform destekliyorsa AEC, NoiseSuppressor ve AGC etkinleştirilir.
- Windows sesi düşük gecikmeli Opus/Ogg olarak `udp://127.0.0.1:5602` adresine
  aktarır; seviye ve ses kuyruk kaybı gösterilir.
- Mikrofon Android kalıcı bildiriminden ve Windows uygulamasından kapatılıp açılabilir.
- 0/90/180/270 derece dönüşe ek olarak yatay ayna kontrolü eklendi; dönüş/ayna
  masaüstü önizlemesi ile OBS video çıkışına birlikte uygulanır.
- Android sürümü `0.5.0-mvp`, version code `5` oldu.

## Test notları

1. APK ve Windows ZIP'ini birlikte v0.5.0'a güncelleyin.
2. Önce Android'de mikrofonu kapalı bırakıp 720p30 video akıcılığını test edin.
3. `decode FPS` ve `ekran FPS` değerlerini 30 saniye izleyin. `UI birleştirilen`
   ekran yenilemesi decoder'dan yavaşsa artabilir; `decoder kaybı` ağ/pipe kaybıdır.
4. Ardından Android'de yayını durdurun, `Telefon mikrofonu` seçeneğini açıp yeniden
   başlatın. Android yalnız bu noktada mikrofon izni ister.
5. OBS'de video için `udp://127.0.0.1:5600`, ikinci yalnız-ses Medya Kaynağı için
   `udp://127.0.0.1:5602` kullanın.

Ses ve video şimdilik ayrı OBS kaynaklarıdır; WebRTC timestamp tabanlı tam A/V
senkronu ve Windows sanal mikrofonu bu test paketinde yoktur. Gerçek Windows
sanal kamerası da henüz yoktur.
