# PhoneCam Pro masaüstü workspace

Build edilen .NET 8 çözümü şunları içerir:

- `PhoneCam.App`: WPF pairing, preview, telemetry ve controls UI
- `PhoneCam.Linux`: Avalonia Linux pairing, preview, telemetry ve controls UI
- `PhoneCam.Core`: PCP1 frame/message modelleri ve reconnect backoff
- `PhoneCam.Network`: TLS receiver, tek kullanımlık QR pairing ve token auth
- `PhoneCam.Media`: FFmpeg H.264 decoder ve OBS localhost UDP relay
- `PhoneCam.Security`: Windows certificate/DPAPI ve Unix izinli identity/token-hash kaydı
- `PhoneCam.Obs`: bağımlılıksız OBS Media Source yönergeleri
- `PhoneCam.Tests`: protocol, security ve gerçek TLS handshake integration testleri

Native OBS source `../obs-plugin/phonecam-pro` altındadır. `PhoneCam.VirtualCamera`
ve `PhoneCam.Diagnostics` dizinleri sonraki faz sınırıdır;
mevcut executable sistem sanal kamerası kaydetmez. Runtime preview için FFmpeg
`PATH` üzerinde veya executable yanındaki `ffmpeg/ffmpeg.exe` konumunda olmalıdır.

```powershell
dotnet restore PhoneCam.Pro.sln
dotnet build PhoneCam.Pro.sln -c Debug
dotnet test PhoneCam.Pro.sln -c Debug
```

Linux uygulaması:

```bash
dotnet run --project PhoneCam.Linux/PhoneCam.Linux.csproj -c Debug
```
