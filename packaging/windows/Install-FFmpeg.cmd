@echo off
setlocal

echo PhoneCam Pro - FFmpeg kurulumu
echo.

where winget >nul 2>&1
if errorlevel 1 (
  echo HATA: Windows Package Manager ^(winget^) bulunamadi.
  echo Microsoft Store'dan "App Installer" uygulamasini kurup bu dosyayi yeniden calistirin.
  echo https://aka.ms/getwinget
  pause
  exit /b 1
)

winget install --id Gyan.FFmpeg.Essentials --exact --source winget --accept-package-agreements --accept-source-agreements
if errorlevel 1 (
  echo.
  echo HATA: FFmpeg kurulumu tamamlanamadi.
  echo Ayrintili kurulum icin README-FIRST.txt dosyasini okuyun.
  pause
  exit /b 1
)

echo.
echo FFmpeg kuruldu. PhoneCam Pro aciksa kapatip yeniden baslatin.
pause
exit /b 0
