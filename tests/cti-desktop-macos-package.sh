#!/usr/bin/env bash
# Mount the candidate read-only and simulate the Finder copy in a temp folder.
set -Eeuo pipefail
[[ $# -eq 1 && -f $1 && "$(uname -s):$(uname -m)" == Darwin:arm64 && $EUID -ne 0 ]]
source_dir=$(cd -- "$(dirname -- "$1")" && pwd -P)
dmg="$source_dir/$(basename -- "$1")"
(cd "$source_dir" && shasum -a 256 --check "$(basename -- "$dmg").sha256")
hdiutil verify "$dmg"

fixture=$(mktemp -d)
mount_point="$fixture/Mounted CTI"
installed="$fixture/Test Applications/CTI.app"
mounted=0
cleanup() {
    local status=$?
    if [[ $mounted == 1 ]] && ! hdiutil detach "$mount_point" -quiet; then
        printf 'Could not detach the read-only test image; leaving the fixture at %s\n' "$fixture" >&2
        exit 1
    fi
    rm -rf -- "$fixture"
    exit "$status"
}
trap cleanup EXIT
mkdir -p "$mount_point" "$(dirname -- "$installed")"
hdiutil attach -readonly -nobrowse -mountpoint "$mount_point" "$dmg"
mounted=1
test -d "$mount_point/CTI.app"
test "$(readlink "$mount_point/Applications")" = /Applications
codesign --verify --deep --strict "$mount_point/CTI.app"
ditto "$mount_point/CTI.app" "$installed"
hdiutil detach "$mount_point" -quiet
mounted=0

codesign --verify --deep --strict "$installed"
info="$installed/Contents/Info.plist"
plutil -lint "$info"
[[ "$(plutil -extract CFBundleIdentifier raw -o - "$info")" == com.emecworks.cti.desktop ]]
[[ "$(plutil -extract CFBundleExecutable raw -o - "$info")" == CtiDesktop ]]
[[ "$(plutil -extract LSMinimumSystemVersion raw -o - "$info")" == 15.0 ]]
test -s "$installed/Contents/Resources/CTI.icns"
test -s "$installed/Contents/Resources/LICENSE.txt"
test -s "$installed/Contents/Resources/ThirdPartyNotices/Runtime packages.txt"
test "$(readlink "$installed/Contents/MacOS/libhostfxr.dylib")" = ../Frameworks/libhostfxr.dylib
test "$(readlink "$installed/Contents/Resources/Runtime/libhostfxr.dylib")" = ../../Frameworks/libhostfxr.dylib
test -f "$installed/Contents/Frameworks/libhostfxr.dylib"
test "$(readlink "$installed/Contents/MacOS/CtiDesktop.dll")" = ../Resources/Runtime/CtiDesktop.dll
test -f "$installed/Contents/Resources/Runtime/CtiDesktop.dll"
test ! -e "$installed/Contents/MacOS/CtiCore"
[[ "$(lipo -archs "$installed/Contents/MacOS/CtiDesktop")" == arm64 ]]

export HOME="$fixture/home" XDG_DATA_HOME="$fixture/data" TMPDIR="$fixture/tmp"
export DOTNET_ROOT=/nonexistent DOTNET_ROOT_ARM64=/nonexistent
archive="$HOME/Library/Application Support/Emecworks/CTI-Core/articles.sqlite3"
mkdir -p "$(dirname -- "$archive")" "$TMPDIR" "$XDG_DATA_HOME"
printf 'synthetic external archive sentinel\n' >"$archive"
digest=$(shasum -a 256 "$archive")
"$installed/Contents/MacOS/CtiDesktop" --smoke-test
rm -rf -- "$installed"
test ! -e "$installed"
test "$(shasum -a 256 "$archive")" = "$digest"
printf 'PASS: macOS disk image checksum, mount/copy, Apple Silicon bundle signature and window/RSS fixture; test archive unchanged.\n'
