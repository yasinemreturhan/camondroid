#!/usr/bin/env bash
set -euo pipefail

readonly OBS_VERSION="32.1.2"
readonly PLUGIN_VERSION="0.1.0"
readonly OBS_SOURCE_SHA256="c6532380c68a75327fe8b551461adeca8f184dcbe4015096251a6de76362a554"
readonly OBS_RUNTIME_SHA256="8d97e4563bd8d22d03e63042aa7dccede1d555c9bd35ce8a9e5019b0d0201bf6"

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
PLUGIN_DIR="$ROOT_DIR/obs-plugin/phonecam-pro"
ARTIFACT_DIR="$ROOT_DIR/artifacts/obs-plugin-windows"
CACHE_DIR="$ARTIFACT_DIR/cache"
WORK_DIR="$ARTIFACT_DIR/build-cross"
STAGE_DIR="$ARTIFACT_DIR/stage"
ARCHIVE="$ARTIFACT_DIR/PhoneCam-Pro-OBS-Plugin-Windows-x64-v${PLUGIN_VERSION}-obs${OBS_VERSION}.zip"
SOURCE_ARCHIVE="$CACHE_DIR/OBS-Studio-${OBS_VERSION}-Sources.tar.gz"
RUNTIME_ARCHIVE="$CACHE_DIR/OBS-Studio-${OBS_VERSION}-Windows-x64.zip"

require_command() {
  if ! command -v "$1" >/dev/null 2>&1; then
    echo "Missing build dependency: $1" >&2
    exit 2
  fi
}

download_verified() {
  local url="$1"
  local destination="$2"
  local expected_hash="$3"

  if [[ ! -f "$destination" ]] || ! echo "$expected_hash  $destination" | sha256sum --check --status; then
    rm -f "$destination"
    curl --fail --location --retry 3 --output "$destination" "$url"
  fi
  echo "$expected_hash  $destination" | sha256sum --check --status
}

for command in curl gendef sha256sum tar timeout unzip zip x86_64-w64-mingw32-dlltool \
  x86_64-w64-mingw32-gcc x86_64-w64-mingw32-objdump; do
  require_command "$command"
done

mkdir -p "$CACHE_DIR"
download_verified \
  "https://github.com/obsproject/obs-studio/releases/download/${OBS_VERSION}/OBS-Studio-${OBS_VERSION}-Sources.tar.gz" \
  "$SOURCE_ARCHIVE" "$OBS_SOURCE_SHA256"
download_verified \
  "https://github.com/obsproject/obs-studio/releases/download/${OBS_VERSION}/OBS-Studio-${OBS_VERSION}-Windows-x64.zip" \
  "$RUNTIME_ARCHIVE" "$OBS_RUNTIME_SHA256"

rm -rf "$WORK_DIR" "$STAGE_DIR" "$ARCHIVE" "$ARTIFACT_DIR/SHA256SUMS.txt"
mkdir -p "$WORK_DIR/source" "$WORK_DIR/runtime" "$WORK_DIR/output" \
  "$STAGE_DIR/phonecam-pro/bin/64bit" "$STAGE_DIR/phonecam-pro/data"

tar -xzf "$SOURCE_ARCHIVE" -C "$WORK_DIR/source"
unzip -q "$RUNTIME_ARCHIVE" -d "$WORK_DIR/runtime"

OBS_SOURCE_DIR="$(find "$WORK_DIR/source" -mindepth 1 -maxdepth 1 -type d -name 'obs-studio-*' -print -quit)"
if [[ -z "$OBS_SOURCE_DIR" ]]; then
  echo "OBS source directory was not found after extraction." >&2
  exit 3
fi

pushd "$WORK_DIR/output" >/dev/null
gendef "$WORK_DIR/runtime/bin/64bit/obs.dll"
x86_64-w64-mingw32-dlltool -d obs.def -D obs.dll -l libobs.dll.a

x86_64-w64-mingw32-gcc \
  -shared -O2 -std=c17 -Wall -Wextra -Wpedantic -Werror -static-libgcc \
  -Wl,--no-insert-timestamp \
  -DPHONECAM_PLUGIN_VERSION="\"${PLUGIN_VERSION}-windows\"" \
  -I"$ROOT_DIR/packaging/obs-plugin/windows" \
  -I"$OBS_SOURCE_DIR/libobs" \
  -o phonecam-pro.dll \
  "$PLUGIN_DIR/src/plugin-main.c" \
  "$PLUGIN_DIR/src/phonecam-ports.c" \
  -L. -lobs

x86_64-w64-mingw32-objdump -p phonecam-pro.dll > phonecam-pro.pe.txt
grep -q "DLL Name: obs.dll" phonecam-pro.pe.txt
grep -q "obs_module_load" phonecam-pro.pe.txt
grep -q "obs_module_ver" phonecam-pro.pe.txt
popd >/dev/null

x86_64-w64-mingw32-gcc \
  -O2 -std=c17 -Wall -Wextra -Wpedantic -Werror \
  -o "$WORK_DIR/output/phonecam-windows-load-smoke.exe" \
  "$PLUGIN_DIR/tests/phonecam-windows-load-smoke.c"

WINE64_COMMAND="${WINE64_COMMAND:-}"
if [[ -z "$WINE64_COMMAND" && -x /usr/lib/wine/wine64 ]]; then
  WINE64_COMMAND=/usr/lib/wine/wine64
fi
if [[ -n "$WINE64_COMMAND" ]]; then
  OBS_DLL_WINDOWS="Z:$(printf '%s' "$WORK_DIR/runtime/bin/64bit/obs.dll" | sed 's,/,\\,g')"
  PLUGIN_DLL_WINDOWS="Z:$(printf '%s' "$WORK_DIR/output/phonecam-pro.dll" | sed 's,/,\\,g')"
  WINEDEBUG=-all WINEPREFIX="$WORK_DIR/wine-prefix" timeout 90 \
    "$WINE64_COMMAND" "$WORK_DIR/output/phonecam-windows-load-smoke.exe" \
    "$OBS_DLL_WINDOWS" "$PLUGIN_DLL_WINDOWS"
  if command -v wineserver >/dev/null 2>&1; then
    WINEPREFIX="$WORK_DIR/wine-prefix" wineserver -w
  elif [[ -x /usr/lib/wine/wineserver ]]; then
    WINEPREFIX="$WORK_DIR/wine-prefix" /usr/lib/wine/wineserver -w
  fi
else
  echo "Wine64 is unavailable; PE import/export checks passed but Windows LoadLibrary smoke was skipped."
fi

install -m 0644 "$WORK_DIR/output/phonecam-pro.dll" "$STAGE_DIR/phonecam-pro/bin/64bit/"
cp -R "$PLUGIN_DIR/data/." "$STAGE_DIR/phonecam-pro/data/"
install -m 0644 "$ROOT_DIR/packaging/obs-plugin/windows/Install-PhoneCam-OBS.ps1" "$STAGE_DIR/"
install -m 0644 "$ROOT_DIR/packaging/obs-plugin/windows/Install-PhoneCam-OBS.cmd" "$STAGE_DIR/"
install -m 0644 "$ROOT_DIR/packaging/obs-plugin/windows/README-FIRST.txt" "$STAGE_DIR/"

SOURCE_DATE_EPOCH="${SOURCE_DATE_EPOCH:-$(git -C "$ROOT_DIR" log -1 --format=%ct)}"
find "$STAGE_DIR" -exec touch -h -d "@${SOURCE_DATE_EPOCH}" {} +

pushd "$STAGE_DIR" >/dev/null
zip -X -q -r "$ARCHIVE" .
popd >/dev/null

(
  cd "$ARTIFACT_DIR"
  sha256sum "$(basename "$ARCHIVE")" > SHA256SUMS.txt
)

echo "Created $ARCHIVE"
