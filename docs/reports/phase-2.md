# Faz 2 raporu — Yerel Android kamera prototipi

## Tamamlananlar

- Kotlin/Compose, minSdk 29, compile/target SDK 35 modüler Android proje kuruldu.
- Kamera runtime izni ve kullanıcı görünür başlangıç ekranı eklendi.
- Direct, logical ve logical physical-child Camera2 keşfi uygulandı.
- Direct ID'ler sıralı open/close probe ile gerçekten açılabilir olarak doğrulanıyor.
- Facing, focal length, sensor size, zoom, resolution/FPS, AF/manual, OIS/EIS,
  torch, extension ve hardware-level metadata parser'ı eklendi.
- Lens etiketi conservative FOV tahmini ve açık `(tahmini)` işaretiyle üretildi.
- Capability filtreli 720p/1080p 30 FPS yerel Camera2 önizleme eklendi.
- Modern `SessionConfiguration`, iptal edilebilir coroutine ve güvenli
  camera/session/Surface kapanışıyla switch akışı kuruldu.
- Thermal status/headroom, batarya/şarj ve power-save telemetrisi eklendi;
  headroom çağrısı 10 saniye sınırıyla cache'leniyor ve Celsius üretilmiyor.
- Saf lens/profile/thermal domain policy testleri eklendi.
- Application ID `phonecam.applicationId` Gradle property ile değiştirilebilir.

## Test edilenler

- `./gradlew test`: 8 test, 0 failure, 0 skipped.
- `./gradlew :app:assembleDebug`: başarılı.
- `./gradlew :app:lintDebug`: 0 error; yalnız pinned dependency update uyarıları.
- Üretilen artifact: `android-app/app/build/outputs/apk/debug/app-debug.apk`.

## Bilinen sorunlar

- Fiziksel cihaz instrumentation testi bu ortamda çalıştırılmadı.
- Preview rotation/crop transform ve manual camera controls Faz 9 kapsamındadır.
- Camera+encoder capability kesişimi encoder Faz 3'te eklenince tamamlanacaktır;
  Faz 2 yalnız SurfaceTexture camera capability'sini doğrular.
- Critical grace timer/hysteresis ve tam profile controller Faz 5'tedir; bu sürüm
  Emergency/Shutdown'da preview'ı durdurur ve uygun düşük profile geçebilir.
- Ağ, ses, foreground service ve Windows tarafı bu fazda yoktur.

## Cihaz veya sistem kısıtlamaları

- Physical child ID metadata'da görünse de direct listede değilse ayrı açılamaz.
- Thermal headroom API 30 öncesinde veya OEM desteği yoksa `null` görünür.
- Emulator lens/thermal sonucu üretim uyumluluğu kanıtı değildir.

## Sonraki adım

- Gerçek cihaz test matrisinde Faz 2'yi doğrula; ardından libwebrtc ve Windows 11
  spike kapılarını kapatıp Faz 3 güvenli Wi-Fi desktop preview'a geç.
