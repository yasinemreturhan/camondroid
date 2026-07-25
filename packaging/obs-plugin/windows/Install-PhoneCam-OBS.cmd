@echo off
setlocal
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Install-PhoneCam-OBS.ps1"
if errorlevel 1 (
  echo.
  echo Kurulum basarisiz. Yukaridaki hata mesajini kontrol edin.
  pause
  exit /b 1
)
echo.
echo Kurulum tamamlandi. OBS Studio'yu yeniden baslatin.
pause
