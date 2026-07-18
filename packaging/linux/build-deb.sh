#!/usr/bin/env bash
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
dotnet_command="${DOTNET_COMMAND:-dotnet}"
artifact_root="${repo_root}/artifacts/linux"
publish_root="${artifact_root}/publish"
package_root="${artifact_root}/package"

rm -rf "${publish_root}" "${package_root}"
mkdir -p "${publish_root}" "${package_root}/opt/phonecam-pro"

"${dotnet_command}" publish \
  "${repo_root}/desktop-app/PhoneCam.Linux/PhoneCam.Linux.csproj" \
  -c Release \
  -r linux-x64 \
  --self-contained true \
  -o "${publish_root}"

cp -a "${repo_root}/packaging/linux/debian/." "${package_root}/"
cp -a "${publish_root}/." "${package_root}/opt/phonecam-pro/"
chmod 0755 "${package_root}/opt/phonecam-pro/PhoneCam.Pro.Linux"
dpkg-deb --root-owner-group --build "${package_root}" "${artifact_root}/PhoneCam-Pro-Linux-x64-v0.6.0-mvp.deb"
