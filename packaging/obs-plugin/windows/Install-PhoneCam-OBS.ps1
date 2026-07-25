[CmdletBinding()]
param()

$ErrorActionPreference = "Stop"

function Test-Administrator {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = [Security.Principal.WindowsPrincipal]::new($identity)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

if (-not (Test-Administrator)) {
    $arguments = @(
        "-NoProfile",
        "-ExecutionPolicy", "Bypass",
        "-File", ('"{0}"' -f $PSCommandPath)
    )
    $process = Start-Process -FilePath "powershell.exe" -Verb RunAs -ArgumentList $arguments -Wait -PassThru
    exit $process.ExitCode
}

if (Get-Process -Name "obs64" -ErrorAction SilentlyContinue) {
    throw "OBS Studio acik. OBS'yi tamamen kapatip kurulumu yeniden calistirin."
}

$source = Join-Path $PSScriptRoot "phonecam-pro"
$sourceDll = Join-Path $source "bin\64bit\phonecam-pro.dll"
$destination = Join-Path $env:ProgramData "obs-studio\plugins\phonecam-pro"

if (-not (Test-Path -LiteralPath $sourceDll -PathType Leaf)) {
    throw "Paket eksik: phonecam-pro.dll bulunamadi. ZIP'in tamamini cikardiginizdan emin olun."
}

if (Test-Path -LiteralPath $destination) {
    Remove-Item -LiteralPath $destination -Recurse -Force
}

New-Item -ItemType Directory -Path $destination -Force | Out-Null
Copy-Item -Path (Join-Path $source "*") -Destination $destination -Recurse -Force

Write-Host "PhoneCam Pro OBS eklentisi kuruldu:" -ForegroundColor Green
Write-Host $destination
Write-Host "OBS'yi acip Kaynaklar > + > PhoneCam Pro secin."
