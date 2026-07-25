# Session Resume — 2026-07-23

## Proje
Android telefonu Windows bilgisayarda düşük gecikmeli sanal kamera olarak kullanan uygulama (camondroid / PhoneCam Pro).

## Önceki Session'da Yapılanlar
- T1: Android/Desktop transport interface katmanı tamamlandı (WebRTC geçişi için adapter)
- OBS Windows plugin DLL build edildi, Linux .so paketi hazır
- Kullanıcı kararı: OBS plugin yerine **Windows sanal kamera** öncelikli

## Devam Edilecek İş
**Windows Virtual Camera** — .NET 8 SDK ile (Visual Studio gereksiz).

Seçilen yaklaşım: Windows 11'de çalışan `MFCreateVirtualCamera` (Media Foundation, modern API).

Hedef: Telefon kamerası, OBS'de değil Windows'un kendi kamera listesinde sanal cihaz olarak görünsün (Meet, Teams, Zoom, OBS hepsi çalışsın).

Teknik yol:
- C# / .NET 8 sınıf kütüphanesi
- Windows Media Foundation Virtual Camera API'si
- Telefon video stream'ini sanal kamera frame'lerine besle
- `dotnet build` ile derlenebilir olmalı (CI/cross-build uyumlu)

## Mevcut Durum
Kod yazımı başlamıştı ama önceki session kesildi. Sıfırdan başla:
1. `desktop-app/VirtualCamera/` dizininde .NET 8 projesi oluştur
2. MF Virtual Camera entegrasyonunu yaz
3. `dotnet build` ile doğrula
4. Telefon stream'i ile bağla

Sorma, yap. Önce proje yapısını ve build'i çalışır hale getir.
