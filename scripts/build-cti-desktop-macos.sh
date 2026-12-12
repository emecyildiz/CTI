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
frameworks="$bundle/Contents/Frameworks"
install -d "$payload" "$resources/Runtime" "$resources/ThirdPartyNotices" "$frameworks" "$stage/CTI.iconset"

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

# macOS signs native code in the standard code directories and seals managed
# assemblies as resources. The app host still probes next to its executable.
shopt -s dotglob
for item in "$payload"/*; do
    leaf=${item##*/}
    case "$leaf" in
        CtiDesktop|createdump) continue ;;
        *.dylib) location=Frameworks ;;
        *) location=Resources/Runtime ;;
    esac
    mv "$item" "$bundle/Contents/$location/$leaf"
    ln -s "../$location/$leaf" "$item"
    if [[ "$location" == Frameworks ]]; then
        # The .NET host canonicalizes the managed entry assembly path before
        # probing for hostfxr, so native files must also resolve from Runtime.
        ln -s "../../Frameworks/$leaf" "$resources/Runtime/$leaf"
    fi
done
shopt -u dotglob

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
sign_preview() {
    local target=$1 attempt result
    for attempt in 1 2 3; do
        if result=$(LC_ALL=C codesign --force --sign - --timestamp=none "$target" 2>&1); then
            return 0
        fi
        printf '%s\n' "$result" >&2
        # A hosted runner clock can jump during signing. Never skip verification
        # or retry unrelated signing errors.
        if [[ "$result" != *"timestamps differ by "* || $attempt == 3 ]]; then return 1; fi
        sleep 2
    done
}
[[ "$(lipo -archs "$payload/CtiDesktop")" == arm64 ]]
while IFS= read -r -d '' native; do
    lipo "$native" -verify_arch arm64
    if ! codesign --display "$native" >/dev/null 2>&1; then sign_preview "$native"; fi
    codesign --verify --strict "$native"
done < <(find "$frameworks" "$payload" -type f \( -name '*.dylib' -o -name createdump \) -print0)
sign_preview "$bundle"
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
