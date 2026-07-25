# PhoneCam Pro OBS source

Native OBS source that combines the PhoneCam Pro receiver's localhost H.264
video and Opus microphone outputs into one source. It never opens a LAN socket;
URLs are generated only as `udp://127.0.0.1:<port>`.

## Build on Ubuntu 24.04

```bash
sudo apt install build-essential cmake ninja-build libobs-dev
cmake -S . -B build -G Ninja -DCMAKE_BUILD_TYPE=RelWithDebInfo
cmake --build build
ctest --test-dir build --output-on-failure
sudo cmake --install build
```

Restart OBS, add a source, and select `PhoneCam Pro`. Keep the default ports
`5600` for video and `5602` for phone microphone. The Windows or Linux PhoneCam
receiver must be running because v0.1 deliberately keeps pairing credentials and
TLS termination outside the OBS process.

## Build and install on Windows x64

The repository cross-build script pins and verifies the official OBS Studio
32.1.2 sources and portable Windows runtime:

```bash
sudo apt install gcc-mingw-w64-x86-64-posix mingw-w64-tools unzip zip
packaging/obs-plugin/build-windows-cross.sh
```

Extract the generated Windows ZIP completely, close OBS, and run
`Install-PhoneCam-OBS.cmd`. It installs the module under
`C:\ProgramData\obs-studio\plugins\phonecam-pro`. The package is an unsigned
development build. Its PE imports/exports and `LoadLibrary` behavior are tested;
a real Windows OBS render/audio session remains a physical release gate.

## License boundary

This OBS module is intended for distribution under `GPL-2.0-or-later` because it
links to libobs. The rest of the repository still requires a project-wide
license decision before a public production release.
