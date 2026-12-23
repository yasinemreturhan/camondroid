# Builds everything into dist\: Telekadraj-Setup.exe and Telekadraj.apk
# Needs: .NET 10 SDK, Visual Studio C++ tools, OBS Studio, Inno Setup 6, Android SDK, JDK 17+
param([string]$Dotnet = 'dotnet', [string]$Iscc = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", [string]$ObsSource = "$PSScriptRoot\build\obs-source", [switch]$SkipAndroid)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
New-Item -ItemType Directory -Force "$root\build", "$root\dist" | Out-Null
if (-not (Test-Path "$ObsSource\libobs")) {
  $v = (Get-Item "$env:ProgramFiles\obs-studio\bin\64bit\obs64.exe").VersionInfo.ProductVersion
  git clone -q --depth 1 --branch $v https://github.com/obsproject/obs-studio.git $ObsSource
}
$webview = "$root\build\MicrosoftEdgeWebview2Setup.exe"
if (-not (Test-Path $webview)) { Invoke-WebRequest -UseBasicParsing 'https://go.microsoft.com/fwlink/p/?LinkId=2124703' -OutFile $webview }
if ((Get-AuthenticodeSignature $webview).Status -ne 'Valid') { throw 'WebView2 installer signature is not valid' }
if (Test-Path "$root\build\publish") { Remove-Item -Recurse -Force "$root\build\publish" }

function Start-Step($name, $file, $arguments, $dir) {
  $p = Start-Process $file $arguments -WorkingDirectory $dir -PassThru -WindowStyle Hidden -RedirectStandardOutput "$root\build\$name.log" -RedirectStandardError "$root\build\$name.err"
  $null = $p.Handle
  [pscustomobject]@{ Name = $name; Process = $p }
}
$steps = @(
  Start-Step 'publish' $Dotnet "publish `"$root\windows\Telekadraj\Telekadraj.csproj`" -c Release --self-contained -p:PublishReadyToRun=true -p:DebugType=none -o `"$root\build\publish`"" $root
  Start-Step 'native' 'powershell' "-NoProfile -ExecutionPolicy Bypass -File `"$root\windows\native\build.ps1`" -ObsSource `"$ObsSource`"" $root
)
if (-not $SkipAndroid) { $steps += Start-Step 'android' "$root\android\gradlew.bat" '--no-daemon --console=plain :app:assembleRelease' "$root\android" }
foreach ($s in $steps) { $s.Process.WaitForExit(); if ($s.Process.ExitCode) { Get-Content "$root\build\$($s.Name).log", "$root\build\$($s.Name).err" | Select-Object -Last 30; throw "$($s.Name) failed" } }
& $Iscc /Q "$root\windows\installer\telekadraj.iss"
if ($LASTEXITCODE) { throw 'installer failed' }
if (-not $SkipAndroid) { Copy-Item "$root\android\app\build\outputs\apk\release\app-release.apk" "$root\dist\Telekadraj.apk" }
Get-ChildItem "$root\dist" | ForEach-Object { '{0}  {1:N1} MB' -f $_.Name, ($_.Length / 1MB) }
