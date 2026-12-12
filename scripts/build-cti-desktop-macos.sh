#!/usr/bin/env bash
set -Eeuo pipefail

pattern='^([0-9]+\.[0-9]+\.[0-9]+)-preview\.([1-9][0-9]{0,3})$'
if [[ $# -ne 2 || ! ${1:-} =~ $pattern ]]; then
    printf 'Usage: bash %s X.Y.Z-preview.N OUTPUT_DIRECTORY\n' "$0" >&2
    exit 2
fi
version=$1
bundle_version=${BASH_REMATCH[1]}
build_number=${BASH_REMATCH[2]}
if [[ "$(uname -s):$(uname -m)" != Darwin:arm64 ]]; then
    printf 'Build this preview on macOS with Apple Silicon.\n' >&2
    exit 2
fi
for command in dotnet python3 sips iconutil codesign hdiutil lipo plutil; do command -v "$command" >/dev/null; done
[[ $(dotnet --version) =~ ^10\.0\. ]] || { printf 'Select a .NET 10 SDK first.\n' >&2; exit 2; }
repo=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd -P)
mkdir -p -- "$2"
output=$(cd -- "$2" && pwd -P)
name="CTI-Desktop-$version-macOS-Apple-Silicon.dmg"
for target in "$output/$name" "$output/$name.sha256"; do
    [[ ! -e "$target" && ! -L "$target" ]] || { printf 'Refusing to overwrite existing output.\n' >&2; exit 2; }
done
stage=$(mktemp -d "$output/.cti-dmg.XXXXXXXX")
trap 'rm -rf -- "$stage"' EXIT
umask 022
bundle="$stage/image/CTI.app"
payload="$bundle/Contents/MacOS"
resources="$bundle/Contents/Resources"
install -d "$payload" "$resources/ThirdPartyNotices" "$stage/CTI.iconset"

dotnet publish "$repo/app/cti-desktop/CtiDesktop.csproj" -c Release -r osx-arm64 --self-contained \
    -o "$payload" --artifacts-path "$stage/build" --warnaserror -p:NuGetAuditMode=all "-p:Version=$version"
test -x "$payload/CtiDesktop"
test -f "$payload/libhostfxr.dylib"
test -f "$payload/libcoreclr.dylib"
test -f "$payload/CtiCore.dll"
rm -f -- "$payload/CtiCore"
python3 "$repo/scripts/cti-desktop-package-notices.py" osx-arm64 \
    "$payload" "$stage/build/obj/CtiDesktop/project.assets.json" "$resources/ThirdPartyNotices"
install -m 0644 "$repo/LICENSE" "$resources/LICENSE.txt"

icon="$repo/app/cti-desktop/Assets/cti.png"
for size in 16 32 128 256 512; do
    doubled=$((size * 2))
    sips -z "$size" "$size" "$icon" --out "$stage/CTI.iconset/icon_${size}x${size}.png" >/dev/null
    sips -z "$doubled" "$doubled" "$icon" --out "$stage/CTI.iconset/icon_${size}x${size}@2x.png" >/dev/null
done
iconutil -c icns "$stage/CTI.iconset" -o "$resources/CTI.icns"
info="$bundle/Contents/Info.plist"
install -m 0644 "$repo/installer/desktop/CTI.Info.plist" "$info"
plutil -replace CFBundleShortVersionString -string "$bundle_version" "$info"
plutil -replace CFBundleVersion -string "$build_number" "$info"
plutil -lint "$info"

# Preview only: sign the bundled code ad hoc for local integrity checks. This
# does not establish a Developer ID identity or pass Apple's notarization gate.
[[ "$(lipo -archs "$payload/CtiDesktop")" == arm64 ]]
while IFS= read -r -d '' native; do
    lipo "$native" -verify_arch arm64
    codesign --force --sign - --timestamp=none "$native"
done < <(find "$payload" -type f \( -name '*.dylib' -o -name createdump \) -print0)
codesign --force --sign - --timestamp=none "$bundle"
codesign --verify --deep --strict "$bundle"

ln -s /Applications "$stage/image/Applications"
hdiutil create -srcfolder "$stage/image" -volname 'CTI Desktop' -format UDZO -fs HFS+ "$stage/$name"
(cd "$stage" && shasum -a 256 "$name" >"$name.sha256")
ln "$stage/$name" "$output/$name"
if ! ln "$stage/$name.sha256" "$output/$name.sha256"; then
    rm -- "$output/$name"
    exit 1
fi
printf 'Created %s and SHA-256. Ad hoc testing only; no Release was published.\n' "$output/$name"
