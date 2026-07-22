# Medya transport evrimi

Tarih: 2026-07-18. Bu karar Android önceliklidir; USB, Wi-Fi ve ileride iOS için
ayrı medya protokolleri üretmemeyi hedefler.

## Karar

Üretim medya katmanı **WebRTC RTP/RTCP + DTLS-SRTP**, eşleştirme ve signaling
katmanı mevcut sertifika-sabitlenmiş TLS olacaktır. Varsayılan kurulum yalnız
yerel ağ host candidate'larını kullanır; internet, STUN veya TURN kendiliğinden
açılmaz. Wi-Fi/USB değişiminde kontrollü ICE restart yapılır.

WebRTC seçiminin nedeni yalnız “UDP olması” değildir. RTP zaman damgaları, RTCP,
NACK/PLI, paket yeniden iletimi, jitter yönetimi, congestion feedback, bitrate
adaptasyonu, H.264 ve Opus'un aynı oturumda senkronlanması bu ürünün donma ve A/V
sync problemleriyle doğrudan eşleşir. WebRTC medya transportunda RTP'yi zorunlu
kılar; kayıp geri bildirimi ve ağ kapasitesine uyum standardın parçasıdır.

Kaynaklar: [W3C WebRTC Recommendation](https://www.w3.org/TR/webrtc/),
[RFC 8834 — WebRTC RTP media transport](https://www.rfc-editor.org/rfc/rfc8834.html),
[RFC 8836 — interactive media congestion control](https://www.rfc-editor.org/rfc/rfc8836.html).

## Alternatiflerin değerlendirmesi

| Seçenek | Güçlü taraf | Neden ana yol değil |
|---|---|---|
| Mevcut PCP1/TLS/TCP | Küçük, güvenli, çalışan dikey dilim | Head-of-line blocking; jitter/NACK/congestion ve doğal A/V sync yok |
| SRT | Kayıplı contribution yayınında güçlü ARQ ve şifreleme | Broadcast odaklı; interaktif kamera kontrolü, çoklu A/V track ve WebRTC ekosistemi kadar doğal değil |
| Özel QUIC/datagram | Modern ve esnek | Jitter buffer, RTP feedback, codec packetization ve congestion davranışını yeniden yazma riski |
| Ham RTP/UDP | En küçük paketleme yükü | Güvenlik, ICE, feedback, pacing ve recovery ürün ekibine kalır |
| WebRTC | İnteraktif A/V, multi-track, platformlar arası standart | Native build büyük ve API upgrade maliyeti yüksek; sabitlenmiş sürüm gerekir |

SRT, ileride stüdyo/NDI benzeri contribution çıkışı için adapter olabilir; telefon
ile masaüstü arasındaki ana interaktif transport değildir. SRT'nin resmi projesi
de düşük gecikmeli canlı yayın ve ARQ kullanımını vurgular:
[Haivision SRT](https://github.com/Haivision/srt).

## Native uygulama seçimi

İlk üretim spike'ı Google WebRTC native kaynak ağacının sabitlenmiş bir milestone
commit'iyle yapılacaktır. Android MediaCodec ve iOS VideoToolbox hardware encoder
adapter'ları upstream kaynakta vardır; Windows, Linux, Android ve iOS resmi native
build hedefleridir. Buna karşılık checkout/build zinciri büyüktür ve native API'de
uyumsuz değişiklik olabilir. Bu nedenle:

- commit SHA, GN argümanları ve patch set lockfile'da sabitlenir;
- CI binary ve license/NOTICE üretir;
- uygulama yalnız projeye ait dar C ABI/Kotlin/Swift adapter'ını görür;
- WebRTC internal header'ları domain katmanına sızmaz;
- milestone yükseltmesi ayrı benchmark ve soak-test kapısıdır.

Kaynaklar: [WebRTC native platform/build kapsamı](https://webrtc.googlesource.com/src/+/main/docs/native-code/development/),
[Android MediaCodec hardware encoder](https://webrtc.googlesource.com/src/+/refs/heads/main/sdk/android/src/java/org/webrtc/HardwareVideoEncoder.java),
[native API değişim sınırı](https://webrtc.googlesource.com/src.git/+/75f18fca8eef7c27073923c46ff73be5ba0e0491/native-api.md).

**T2 spike sapması (Windows):** Android tarafı yukarıdaki plana uygun — Google'ın
native WebRTC'sinin prebuilt paketi (`io.github.webrtc-sdk:android`) kullanılıyor.
Windows tarafında ise .NET için resmi native wrapper (Microsoft.MixedReality.WebRTC)
2021'de terk edildi ve güncel değil; spike için bunun yerine aktif bakımlı, saf .NET
WebRTC yığını **SIPSorcery** kullanıldı. Aynı standardı (RTP/RTCP, DTLS-SRTP, ICE,
NACK/PLI) konuşuyor ve bu commit'te gerçek loopback testleriyle doğrulandı, ama T3
üretim geçişine geçmeden önce native/pinned build ile SIPSorcery arasında bilinçli
bir karar verilmesi gerekiyor (native = Android ile aynı kod tabanı ve donanım
encoder erişimi; SIPSorcery = küçük bağımlılık, kolay bakım, ama Windows'ta ayrı bir
WebRTC implementasyonu).

## Aşamalı geçiş

1. **T0 — çalışan USB/IP (tamamlandı):** USB tethering adaptörünü seç, mevcut
   PCP1/TLS/TCP'yi kablo üzerinden çalıştır ve Wi-Fi/USB ölçüm tabanı oluştur.
2. **T1 — adapter sınırı (tamamlandı):** `ISignalingTransport`, `IMediaTransport`,
   capture timestamp ve per-session metrics sözleşmeleri Android
   (`core/network/.../transport/`) ve Windows (`PhoneCam.Network/Transport.cs`,
   `SessionMetrics.cs`) tarafında çıkarıldı. `Pcp1Transport` (Android) ve
   `PhoneCamServer` (Windows) bu arayüzleri PCP1/TLS/TCP üzerinde değiştirmeden
   uyguluyor; sıra numaralandırma artık transport'a ait, çağıranlara değil.
   Sıradaki adım T2 WebRTC spike'ıdır.
3. **T2 — tek telefon WebRTC spike (devam ediyor):**
   - SDP offer/answer ve ICE candidate mesajları PCP1 sinyalleşme kanalına eklendi
     (`SDP_OFFER`/`SDP_ANSWER`/`ICE_CANDIDATE` frame tipleri, `WebRtcSignalingCodec`
     her iki platformda), gerçek uçtan uca testlerle doğrulandı.
   - Windows: `PhoneCam.Network/WebRtcMediaTransport.cs` gerçek bir
     `RTCPeerConnection` ile çalışıyor — **native Google WebRTC yerine SIPSorcery**
     kullanıyor, çünkü .NET için resmi wrapper (Microsoft.MixedReality.WebRTC) 2021'de
     terk edildi. RTP/ICE/DTLS-SRTP tam gerçek, loopback testlerle doğrulandı (47 test,
     20 KB keyframe FU-A parçalanma/birleştirme dahil). Video-only; ses için Android
     tarafında henüz Opus encoder yok.
   - Android: `core/network/.../transport/WebRtcMediaTransport.kt` gerçek
     `io.github.webrtc-sdk:android` (Google'ın native WebRTC'sinin prebuilt paketi)
     API'sine karşı derleniyor ama **cihazda doğrulanmadı** — `PeerConnectionFactory`
     JNI üzerinden native `.so` yüklüyor, bu da düz JVM testinde çalışmıyor; gerçek
     telefon/emulator gerekiyor.
   - Eksik: 1080p karşılaştırması yok, transport-cc/gerçek Wi-Fi-USB gecikme ölçümü
     yapılmadı (gerçek donanım gerektiriyor), ses/Opus yok, Android capture WebRTC'nin
     kendi Camera2Capturer + donanım encoder'ını kullanıyor (mevcut
     `H264SurfaceEncoder` değil).
4. **T3 — üretim geçişi:** 1080p30/60, ICE restart, codec recovery, thermal bitrate
   cap ve PCP1 media fallback.
5. **T4 — çoklu cihaz (transport katmanı tamamlandı):** `PhoneCamServer` artık tek
   bağlantı kilidi tutmuyor; her doğrulanmış telefon kendi `ConnectedPhoneSession`'ını
   alıyor (`ISignalingTransport`+`IMediaTransport`, `PhoneCam.Network/ConnectedPhoneSession.cs`),
   birden fazla telefon aynı anda kimlik doğrulayıp yayın yapabiliyor — gerçek iki-telefon
   testiyle doğrulandı (`TwoPhonesCanAuthenticateAndStreamConcurrently`). Windows/Linux
   UI'ları bağlı telefonları listeliyor, birini "aktif" seçip önizleme/OBS/kontrolleri ona
   yönlendiriyor. Henüz yapılmayan: aynı anda TÜM telefonları OBS'e/virtual camera'ya
   birden dağıtan `MediaHub` — bu hâlâ tek seferde bir telefon "aktif" olacak şekilde
   çalışıyor, docs'un öngördüğü tam çoklu-çıkış henüz yok.

Kabul kapıları 720p30 ve 1080p30 için uçtan uca p50/p95 gecikme, reconnect süresi,
freeze süresi, A/V offset, CPU/GPU, dropped frame ve 60 dakikalık termal trenddir.
