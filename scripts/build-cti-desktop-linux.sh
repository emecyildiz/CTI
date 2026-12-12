#!/usr/bin/env bash
set -Eeuo pipefail

if [[ $# -ne 2 || ! ${1:-} =~ ^[0-9]+\.[0-9]+\.[0-9]+(-[a-zA-Z0-9]+([.-][a-zA-Z0-9]+)*)?$ ]]; then
    printf 'Usage: bash %s VERSION OUTPUT_DIRECTORY\n' "$0" >&2
    exit 2
fi
version=$1
debian_version=${version/-/\~}
repo=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd -P)
if [[ "$(uname -s):$(uname -m)" != Linux:x86_64 ]] ||
    ! ( . /etc/os-release; [[ "${ID}:${VERSION_ID}" == ubuntu:24.04 ]] ); then
    printf 'Build this preview on Ubuntu 24.04 x86-64.\n' >&2
    exit 2
fi
for command in dotnet dpkg-deb desktop-file-validate python3; do command -v "$command" >/dev/null; done
[[ $(dotnet --version) =~ ^10\.0\. ]] || { printf 'Select a .NET 10 SDK first.\n' >&2; exit 2; }
mkdir -p -- "$2"
output=$(cd -- "$2" && pwd -P)
name="CTI-Desktop-$version-Ubuntu-24.04-x64.deb"
for target in "$output/$name" "$output/$name.sha256"; do
    [[ ! -e "$target" && ! -L "$target" ]] || { printf 'Refusing to overwrite existing output.\n' >&2; exit 2; }
done
stage=$(mktemp -d "$output/.cti-deb.XXXXXXXX")
trap 'rm -rf -- "$stage"' EXIT
pkg="$stage/package"
app="$pkg/usr/lib/emecworks-cti"
doc="$pkg/usr/share/doc/emecworks-cti"
umask 022
install -d "$app" "$doc/ThirdPartyNotices" "$pkg/usr/bin" "$pkg/DEBIAN"

dotnet publish "$repo/app/cti-desktop/CtiDesktop.csproj" -c Release -r linux-x64 --self-contained \
    -o "$app" --artifacts-path "$stage/build" --warnaserror -p:NuGetAuditMode=all "-p:Version=$version"
test -x "$app/CtiDesktop"
test -f "$app/libhostfxr.so"
test -f "$app/libcoreclr.so"
test -f "$app/CtiCore.dll"
rm -f -- "$app/CtiCore"
python3 "$repo/scripts/cti-desktop-package-notices.py" linux-x64 \
    "$app" "$stage/build/obj/CtiDesktop/project.assets.json" "$doc/ThirdPartyNotices"
install -m 0644 "$repo/LICENSE" "$doc/copyright"
desktop="$pkg/usr/share/applications/emecworks-cti.desktop"
install -D -m 0644 "$repo/installer/desktop/emecworks-cti.desktop" "$desktop"
desktop-file-validate "$desktop"
install -D -m 0644 "$repo/app/cti-desktop/Assets/cti.svg" "$pkg/usr/share/icons/hicolor/scalable/apps/emecworks-cti.svg"
ln -s ../lib/emecworks-cti/CtiDesktop "$pkg/usr/bin/emecworks-cti"
installed_size=$(du -sk --exclude=DEBIAN -- "$pkg" | cut -f1)
printf '%s\n' \
    'Package: emecworks-cti' "Version: $debian_version" 'Architecture: amd64' \
    'Section: net' 'Priority: optional' 'Maintainer: Emecworks <emecyildiz@posta.mu.edu.tr>' \
    "Installed-Size: $installed_size" \
    'Depends: ca-certificates, libc6, libgcc-s1, libgssapi-krb5-2, libicu74, libssl3t64, libstdc++6, tzdata, zlib1g, libfontconfig1, libice6, libsm6, libx11-6, libxext6, libxrandr2, libxi6, libxcursor1, libgl1, libegl1, xdg-utils' \
    'Recommends: fonts-dejavu-core' 'Homepage: https://github.com/emecyildiz/CTI' \
    'Description: CTI desktop news reader' ' Read news from selected RSS sources in a local archive.' \
    >"$pkg/DEBIAN/control"
dpkg-deb --root-owner-group --build "$pkg" "$stage/$name"
(cd "$stage" && sha256sum -- "$name" >"$name.sha256")
ln -- "$stage/$name" "$output/$name"
if ! ln -- "$stage/$name.sha256" "$output/$name.sha256"; then
    rm -- "$output/$name"
    exit 1
fi
printf 'Created %s and SHA-256. No release was published.\n' "$output/$name"
