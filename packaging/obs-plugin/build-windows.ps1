param(
    [Parameter(Mandatory = $true)]
    [string]$ObsCMakePrefix
)

$ErrorActionPreference = "Stop"
$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "../..")).Path
$ArtifactRoot = Join-Path $RepoRoot "artifacts/obs-plugin-windows"
$BuildRoot = Join-Path $ArtifactRoot "build"
$StageRoot = Join-Path $ArtifactRoot "stage"
$Archive = Join-Path $ArtifactRoot "PhoneCam-Pro-OBS-Plugin-Windows-x64-v0.1.0.zip"

Remove-Item $BuildRoot, $StageRoot -Recurse -Force -ErrorAction SilentlyContinue
New-Item $ArtifactRoot -ItemType Directory -Force | Out-Null

cmake -S (Join-Path $RepoRoot "obs-plugin/phonecam-pro") `
      -B $BuildRoot `
      -G "Visual Studio 17 2022" `
      -A x64 `
      -DCMAKE_PREFIX_PATH=$ObsCMakePrefix
cmake --build $BuildRoot --config RelWithDebInfo
ctest --test-dir $BuildRoot -C RelWithDebInfo --output-on-failure
cmake --install $BuildRoot --prefix $StageRoot --config RelWithDebInfo
Compress-Archive -Path (Join-Path $StageRoot "*") -DestinationPath $Archive -Force
