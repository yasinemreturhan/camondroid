# Builds the OBS plugin and the virtual camera into build\native.
param([string]$ObsSource, [string]$ObsDir = "$env:ProgramFiles\obs-studio", [switch]$Tests)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot; $root = (Resolve-Path "$here\..\..").Path; $out = "$root\build\native"
New-Item -ItemType Directory -Force "$out\obs", "$out\x64", "$out\x86" | Out-Null
$vs = & "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -products * -latest -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
$env:PATH = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer;$env:PATH"
$flags = '/nologo /O2 /MT /W3 /DUNICODE /D_UNICODE /DNDEBUG'
$vcam = "cl $flags /EHsc /std:c++17 /LD `"$here\vcam.cpp`" /Fe:telekadraj-camera.dll /link /DEF:`"$here\vcam.def`" strmiids.lib ole32.lib oleaut32.lib advapi32.lib user32.lib"
$jobs = @{ x64 = @('amd64', $vcam); x86 = @('amd64_x86', $vcam) }
if ($ObsSource) {
  # OBS ships no import library, so derive one from the installed obs.dll.
  $obs = "dumpbin /nologo /exports `"$ObsDir\bin\64bit\obs.dll`" > exports.txt`r`n" +
    "powershell -NoProfile -Command `"'EXPORTS' | Set-Content obs.def; Get-Content exports.txt | Where-Object { `$_ -match '^\s+\d+\s+[0-9A-F]+\s+[0-9A-F]{8}\s+(\S+)' } | ForEach-Object { `$Matches[1] } | Add-Content obs.def`"`r`n" +
    "lib /nologo /def:obs.def /name:obs.dll /machine:x64 /out:obs.lib`r`n" +
    "dumpbin /nologo /exports `"$ObsDir\bin\64bit\w32-pthreads.dll`" > pexports.txt`r`n" +
    "powershell -NoProfile -Command `"'EXPORTS' | Set-Content pt.def; Get-Content pexports.txt | Where-Object { `$_ -match '^\s+\d+\s+[0-9A-F]+\s+[0-9A-F]{8}\s+(\S+)' } | ForEach-Object { `$Matches[1] } | Add-Content pt.def`"`r`n" +
    "lib /nologo /def:pt.def /name:w32-pthreads.dll /machine:x64 /out:pt.lib`r`n" +
    "cl $flags /LD /I. /I`"$ObsSource\libobs`" /I`"$ObsSource\deps\w32-pthreads`" `"$here\obs-plugin.c`" /Fe:telekadraj.dll /link obs.lib pt.lib user32.lib"
  Set-Content "$out\obs\obsconfig.h" "#pragma once`n#define OBS_VERSION `"33`"`n#define OBS_DATA_PATH `"`"`n#define OBS_PLUGIN_PATH `"`"`n#define OBS_PLUGIN_DESTINATION `"`"`n"
  $jobs.obs = @('amd64', $obs)
}
if ($Tests) { New-Item -ItemType Directory -Force "$out\tests" | Out-Null; $jobs.tests = @('amd64', "cl $flags `"$root\tests\probe.c`" /Fe:probe.exe /link winmm.lib user32.lib`r`ncl $flags /EHsc `"$root\tests\vcamtest.cpp`" /Fe:vcamtest.exe /link strmiids.lib ole32.lib") }
$running = foreach ($name in $jobs.Keys) {
  $arch, $cmd = $jobs[$name]
  Set-Content "$out\$name\build.cmd" "@echo off`r`ncd /d `"$out\$name`"`r`ncall `"$vs\VC\Auxiliary\Build\vcvarsall.bat`" $arch >nul`r`n$cmd`r`nexit /b %errorlevel%"
  $p = Start-Process cmd -ArgumentList "/c `"`"$out\$name\build.cmd`" > `"$out\$name\build.log`" 2>&1`"" -PassThru -WindowStyle Hidden
  $null = $p.Handle
  [pscustomobject]@{ Name = $name; Process = $p }
}
$failed = $false
foreach ($r in $running) { $r.Process.WaitForExit(); if ($r.Process.ExitCode) { $failed = $true; Write-Host "FAILED $($r.Name)"; Get-Content "$out\$($r.Name)\build.log" | Select-Object -Last 25 } else { Write-Host "ok $($r.Name)" } }
if ($failed) { exit 1 }
