#!/usr/bin/env bash
# Install/remove only on a disposable host (the GitHub-hosted job in CI).
set -Eeuo pipefail
[[ $# -eq 1 && -f $1 && $EUID -ne 0 ]]
deb=$(realpath -- "$1")
package=emecworks-cti
[[ $(dpkg-deb -f "$deb" Package) == "$package" ]]
[[ $(dpkg-deb -f "$deb" Architecture) == amd64 ]]
(cd -- "$(dirname -- "$deb")" && sha256sum --strict --check "$(basename -- "$deb").sha256")
if dpkg-query -W "$package" >/dev/null 2>&1 || [[ -e /usr/bin/$package || -L /usr/bin/$package || -e /usr/lib/$package ]]; then
    printf 'An existing CTI package or its files were found; refusing the package lifecycle test.\n' >&2
    exit 1
fi
fixture=$(mktemp -d)
installed=0
cleanup() {
    local status=$?
    if [[ $installed == 1 ]]; then sudo -n dpkg --remove "$package" || status=1; fi
    rm -rf -- "$fixture"
    exit "$status"
}
trap cleanup EXIT
export HOME="$fixture/home" XDG_DATA_HOME="$fixture/data" XDG_CONFIG_HOME="$fixture/config" XDG_CACHE_HOME="$fixture/cache"
export XDG_RUNTIME_DIR="$fixture/runtime" TMPDIR="$fixture/tmp" DOTNET_ROOT=/nonexistent
mkdir -p -- "$HOME" "$XDG_DATA_HOME/Emecworks/CTI-Core" "$XDG_CONFIG_HOME" "$XDG_CACHE_HOME" "$TMPDIR"
install -d -m 0700 "$XDG_RUNTIME_DIR"
archive="$XDG_DATA_HOME/Emecworks/CTI-Core/articles.sqlite3"
printf 'sentinel: preserve the existing archive while installing and removing CTI\n' >"$archive"
digest=$(sha256sum -- "$archive")

installed=1
sudo -n apt-get install -y --no-install-recommends "$deb"
[[ $(dpkg-query -W -f='${db:Status-Status}' "$package") == installed ]]
desktop-file-validate "/usr/share/applications/$package.desktop"
test -f "/usr/share/icons/hicolor/scalable/apps/$package.svg"
test -f "/usr/share/doc/$package/copyright"
test -s "/usr/share/doc/$package/ThirdPartyNotices/Runtime packages.txt"
test -f "/usr/lib/$package/libhostfxr.so"
test ! -e "/usr/lib/$package/CtiCore"
timeout 90s xvfb-run -a "/usr/bin/$package" --smoke-test
sudo -n dpkg --remove "$package"
installed=0
test ! -e "/usr/bin/$package"
test ! -L "/usr/bin/$package"
test ! -e "/usr/share/applications/$package.desktop"
test "$(sha256sum -- "$archive")" = "$digest"
printf 'PASS: Ubuntu package checksum, install, desktop entry, self-contained window/RSS fixture, uninstall, and independent user archive.\n'
