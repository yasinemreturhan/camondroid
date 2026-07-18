#!/usr/bin/env bash
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
artifact_root="${repo_root}/artifacts/obs-plugin-linux"
build_root="${artifact_root}/build"
stage_root="${artifact_root}/stage"

rm -rf "${build_root}" "${stage_root}"
cmake_options=(
  -S "${repo_root}/obs-plugin/phonecam-pro"
  -B "${build_root}"
  -G Ninja
  -DCMAKE_BUILD_TYPE=RelWithDebInfo
)
if [[ -f /usr/lib/x86_64-linux-gnu/obs-plugins/obs-ffmpeg.so && -d /usr/share/obs/obs-plugins/obs-ffmpeg ]]; then
  cmake_options+=(
    -DPHONECAM_OBS_FFMPEG_MODULE=/usr/lib/x86_64-linux-gnu/obs-plugins/obs-ffmpeg.so
    -DPHONECAM_OBS_FFMPEG_DATA=/usr/share/obs/obs-plugins/obs-ffmpeg
  )
fi
cmake \
  "${cmake_options[@]}"
cmake --build "${build_root}"
ctest --test-dir "${build_root}" --output-on-failure
cmake --install "${build_root}" --prefix "${stage_root}/usr"
tar -C "${stage_root}" -czf "${artifact_root}/PhoneCam-Pro-OBS-Plugin-Linux-x64-v0.1.0.tar.gz" .
