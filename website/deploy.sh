#!/bin/bash
# Uploads the page and dist/ packages. Usage: website/deploy.sh user@server [ssh options]
set -euo pipefail
cd "$(dirname "$0")/.."
target=$1; shift
out=build/site; rm -rf "$out"; mkdir -p "$out"
cp dist/Telekadraj-Setup.exe dist/Telekadraj.apk website/icon.svg docs/app.png "$out/"
mb() { awk -v b="$(wc -c < "$1")" 'BEGIN { printf "%.0f", b / 1048576 }'; }
sha() { sha256sum "$1" | cut -c1-64; }
sed -e "s/@VERSION@/$(sed -n 's/.*<Version>\(.*\)<.*/\1/p' windows/Telekadraj/Telekadraj.csproj)/" \
  -e "s/@EXE_MB@/$(mb dist/Telekadraj-Setup.exe)/; s/@APK_MB@/$(mb dist/Telekadraj.apk)/" \
  -e "s/@EXE_SHA@/$(sha dist/Telekadraj-Setup.exe)/; s/@APK_SHA@/$(sha dist/Telekadraj.apk)/" website/index.html > "$out/index.html"
# Upload next to the live folder and switch at the end, so nobody downloads half a file.
tar -C "$out" -cf - . | ssh "$@" "$target" 'set -e; d=/opt/telekadraj; rm -rf $d/new; mkdir -p $d/new; tar -C $d/new --no-same-owner -xf -; chmod -R a+rX $d/new; rm -rf $d/old; [ ! -d $d/website ] || mv $d/website $d/old; mv $d/new $d/website; ls -l $d/website'
