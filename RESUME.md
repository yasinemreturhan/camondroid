# Session Resume — 2026-07-25 (güncelleme 2)

_İlk oluşturulma: 2026-07-23. Bu dosya artık git'te takip ediliyor (`dev` branch).
Eski içerik silinmeden, aşağıdaki bölümler halinde güncellendi._

## ÖNEMLİ — dev artık main'in WebRTC işini de içeriyor (07-25, güncelleme 2)

`origin/main`'de, bu dosyanın önceki versiyonunun bahsetmediği **13 commit'lik
ayrı bir geliştirme hattı** bulundu: Android/Windows arası WebRTC transport
katmanı — signaling, ICE/SDP adaylarının sıraya alınması ve Android WebRTC
parser'ına uygun formatlanması, H.264 packetization-mode/profile-level-id,
OBS relay yolunda ses-video senkron düzeltmesi, çoklu telefon bağlantısı
desteği (T4), gerçek cihazda doğrulanmış instrumented test. Bu hat
`feature/windows-obs-plugin` → `dev` hattından tamamen bağımsız gelişmiş.

Commit `069f933` ile **main → dev merge edildi, çakışma çıkmadı** (41 dosya,
brace-balance sanity check temiz). `dotnet`/`gradle` bu sandbox'ta kurulu
değil, gerçek bir build burada çalıştırılamadı — **yeni bir session gerçek
bir toolchain'de (Windows/CI) build'i doğrulamalı**, kod sadece statik olarak
incelendi. main'deki 13 commit'in tam listesi aşağıda Geçmiş bölümünde.

## Proje özeti

Android telefonu Windows bilgisayarda düşük gecikmeli sanal kamera olarak
kullanan uygulama (camondroid / PhoneCam Pro). Üç eş zamanlı geliştirme hattı var:

1. **OBS Studio eklentisi** (native C plugin, `obs-plugin/phonecam-pro/`) —
   telefon görüntüsünü doğrudan OBS kaynağı olarak sunar. Sadece OBS
   içinde çalışır.
2. **Windows sanal kamerası** (`MFCreateVirtualCamera`, Media Foundation,
   .NET 8) — telefon görüntüsünü Windows'un sistem geneli kamera listesine
   sanal cihaz olarak ekler; Meet/Teams/Zoom/OBS dahil her uygulamada çalışır.
3. **WebRTC transport katmanı** — Android/Desktop arası düşük gecikmeli
   iletişim için signaling + ICE/SDP + çoklu bağlantı desteği (yukarı bkz,
   07-25'te main'den dev'e alındı).

Kullanıcı kararı (07-23): **Windows sanal kamera yolu önceliklidir.** OBS
eklentisi bu kararla deprioritize edildi ama terk edilmedi — bkz. aşağı.

Diğer tamamlanmış parça: Android/Desktop transport interface katmanı
(WebRTC geçişi için adapter, "T1").

## Şu an nerede kaldık / Sıradaki adım

**Öncelik #1 — Windows Virtual Camera (aktif, BAŞKA bir session'da devam ediyor):**

`camondroid-virtualcam` isimli izole bir session, `mux/camondroid-virtualcam`
branch'inde (ayrı worktree, bu dizinden bağımsız) tam olarak bu işi yapıyor:
`MFCreateVirtualCamera` ile .NET 8 sınıf kütüphanesi, telefon video stream'ini
sanal kamera frame'lerine besleme.

→ **Yeni bir session bu konuda bir şey başlatmadan önce mutlaka o branch'in
güncel durumunu kontrol etsin** (worktree kök dizini:
`/home/supermux/.mux/worktrees/camondroid-21356eff/`, branch:
`mux/camondroid-virtualcam`). Sıfırdan başlama — muhtemelen ilerleme
kaydedilmiş olacak. O session'ın münhasır sahipliğinde: bu branch'e
checkout / merge / rebase / push YAPMAYIN.

Orijinal teknik plan (referans — virtualcam session'ı muhtemelen zaten
bunu takip ediyor):
- C# / .NET 8 sınıf kütüphanesi, hedef dizin `desktop-app/VirtualCamera/`
- Windows Media Foundation Virtual Camera API'si (`MFCreateVirtualCamera`)
- Telefon video stream'ini sanal kamera frame'lerine besle
- `dotnet build` ile derlenebilir olmalı (CI/cross-build uyumlu, Visual
  Studio gereksiz)

**OBS plugin yolu — bu session'da tamamlandı, `feature/windows-obs-plugin`
üzerindeydi, şimdi `dev`'de:**

Bekleyen (commit edilmemiş) değişiklikler gözden geçirilip commit edildi.
Artık hem Linux hem Windows tarafı paket olarak hazır:
- Linux: `.so` paketi zaten hazırdı (önceki session, `packaging/obs-plugin/build-linux.sh`).
- Windows: mingw ile cross-compile, OBS 32.1.2 kaynak/runtime'ının
  SHA-256 doğrulamalı indirmesi, PE import/export kontrolü, opsiyonel
  Wine64 `LoadLibrary` smoke testi, PowerShell/cmd installer (paketi
  `C:\ProgramData\obs-studio\plugins\phonecam-pro`'ya kurar) — bu
  session'da eklendi (`packaging/obs-plugin/build-windows-cross.sh`,
  `packaging/obs-plugin/windows/`).

Durumu: **Kullanıcı kararına göre hâlâ ikincil öncelik**, ama artık iki
platformda da feature-complete ve paketlenebilir durumda — yarım/atıl iş
değil. Sanal kamera yaklaşımı bir engelle karşılaşırsa ya da OBS'e özel
kullanıcılar için ayrı bir dağıtım kanalı istenirse doğrudan kullanılabilir.
Şu an üzerinde aktif iş yok; `main`'e ne zaman/nasıl alınacağına henüz karar
verilmedi (PR açılmadı).

## Bilinen paralel session'lar

Bu proje üzerinde eşzamanlı birden fazla supermux session'ı var — dikkatli olun:

- **"Windows OBS Plugin-2"** — bu session ile AYNI dizini kullanıyor
  (`/home/supermux/.mux/state/projects/github.com/yasinemreturhan/camondroid`,
  ayrı bir worktree değil). Yeni bir session başlarken `git status` ile
  mevcut durumu tekrar doğrulayın; bu dizinde başka bir session'ın yarım
  kalmış / commit edilmemiş değişiklikleri olabilir.
- **"camondroid-virtualcam"** — izole worktree
  (`/home/supermux/.mux/worktrees/camondroid-21356eff/`), branch
  `mux/camondroid-virtualcam`. Windows sanal kamera (.NET 8,
  `MFCreateVirtualCamera`) üzerinde aktif olarak çalışıyor — bkz. yukarı.
  Bu branch'e DOKUNMAYIN (checkout/merge/rebase/push yok); o session'ın
  münhasır sahipliğinde.

## Geçmiş

- T1: Android/Desktop transport interface katmanı tamamlandı (WebRTC
  geçişi için adapter).
- PhoneCam Pro MVP (07-17 → 07-18): Android protokol varsayılanları,
  Windows video decoder izolasyonu, 60 fps/rotasyon/torch + decoder
  recovery, akıcı video önizleme + telefon sesi, Linux receiver + native
  OBS source, USB ağ transport temeli
  (`d84c508`, `ed414ce`, `5ecbe43`, `1887154`, `0463929`, `eb57d60`,
  `c700d1f`, `86a6578`).
- OBS Windows plugin DLL build edildi, Linux `.so` paketi hazır (07-23'e
  kadarki durum).
- Kullanıcı kararı (07-23): OBS plugin yerine **Windows sanal kamera**
  öncelikli.
- (07-25, bu session) `feature/windows-obs-plugin` üzerindeki 8 commit
  edilmemiş dosya gözden geçirildi — hepsi gerçek/bitmiş kaynak kodu,
  build script'i ve dokümandı (binary/build-artifact yoktu, hiçbiri
  atlanmadı):
  - `7d4813f` — OBS eklentisi için Windows cross-build + installer
    eklendi (mingw, SHA-256 doğrulamalı OBS 32.1.2 indirme, PE kontrolü,
    opsiyonel Wine64 smoke test, PowerShell/cmd installer, CMake install
    layout düzeltmesi, doküman güncellemeleri).
  - `ba3f5dd` — bu RESUME.md dosyası ilk kez commit edildi (önceden
    sadece diskte duruyordu, git dışıydı).
- (07-25) `feature/windows-obs-plugin` HEAD'inden yeni `dev` branch'i
  oluşturuldu ve `origin/dev` olarak push edildi (önceden `dev` branch'i
  yoktu). Bu dosyanın güncel hâli `dev` üzerinde commit edildi.
- (07-25, güncelleme 2) `origin/main`'deki 13 WebRTC commit'i `dev`'e merge
  edildi (`069f933`), çakışmasız:
  - `bb9cb86` signaling/media transport adapter sınırı (T1)
  - `6aa53e8` WebRTC signaling şeması + media transport spike (T2)
  - `63c7d88` deneysel WebRTC yolu canlı uygulamaya opt-in toggle ile bağlandı
  - `afaed60` WebRtcMediaTransport SDK çağrıları main thread'e taşındı (fix)
  - `bd917d4` çoklu eşzamanlı telefon bağlantısı desteği (T4 transport katmanı)
  - `6199c6b` instrumented WebRtcMediaTransport testi, gerçek emülatörde doğrulandı
  - `a4685d9` OBS relay yolunda ses-video senkron düzeltmesi
  - `bae97f7` SDP cevabından önce gelen ICE adaylarının sıraya alınması (fix)
  - `5fef417` ICE adaylarının Android WebRTC parser'ına uygun formatlanması (fix)
  - `f8d7b40` H.264 packetization-mode/profile-level-id açık deklarasyonu (fix)
  - `70ea655` FFmpeg decoder stderr'i UI'a da yansıtma (diag)
  - `8a002f1` decoder çıkışını yapılandırılan çözünürlüğe zorlama (fix)
  - `ef9769f` WebRTC oturumları için keyframe isteklerini RTCP PLI üzerinden yönlendirme (fix)
