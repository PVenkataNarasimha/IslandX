#!/bin/bash
# Builds artifacts/islandx_<version>_amd64.deb. Run it on Ubuntu (or WSL) from anywhere:
#
#   packaging/linux/build-deb.sh                  publishes IslandX.Linux first (needs the .NET 10 SDK)
#   packaging/linux/build-deb.sh <folder>         packs a folder published elsewhere, for example on Windows:
#                                                 dotnet publish IslandX.Linux -c Release -r linux-x64 --self-contained -o <folder>
#
# The app brings its own .NET, so the person installing it needs nothing else.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../.." && pwd)
version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$root/Directory.Build.props")
[ -n "$version" ] || { echo "No <Version> in Directory.Build.props." >&2; exit 1; }
# "~" sorts before the plain version, so a later real release upgrades this test.
deb_version="$version~test1"

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
published=${1:-}
if [ -z "$published" ]; then
    published="$work/publish"
    dotnet publish "$root/IslandX.Linux" -c Release -r linux-x64 --self-contained -o "$published"
fi
[ -f "$published/islandx" ] || { echo "No islandx program in $published." >&2; exit 1; }

pkg="$work/pkg"
install -d -m 755 "$pkg/DEBIAN" "$pkg/usr/lib/islandx" "$pkg/usr/bin"
# Modes set here, not copied: a Windows drive mounted in WSL marks every file executable.
(cd "$published" && find . -type f ! -name '*.pdb' ! -name '*.dbg' -exec install -D -m 644 {} "$pkg/usr/lib/islandx/{}" \;)
chmod 755 "$pkg/usr/lib/islandx/islandx"
ln -s ../lib/islandx/islandx "$pkg/usr/bin/islandx"
install -D -m 644 "$here/islandx.desktop" "$pkg/usr/share/applications/islandx.desktop"
install -D -m 644 "$here/islandx.png" "$pkg/usr/share/icons/hicolor/256x256/apps/islandx.png"

cat > "$pkg/DEBIAN/control" <<CONTROL
Package: islandx
Version: $deb_version
Architecture: amd64
Maintainer: IslandX <noreply@github.com>
Installed-Size: $(du -sk "$pkg/usr" | cut -f1)
Depends: libc6 (>= 2.35), libstdc++6, libfontconfig1, libx11-6, libxext6, libxrandr2, libxi6, libxcursor1, libice6, libsm6, libicu78 | libicu76 | libicu74 | libicu70, libssl3t64 | libssl3, xwayland | xserver-xorg-core
Section: utils
Priority: optional
Homepage: https://github.com/PVenkataNarasimha/IslandX
Description: Dynamic island for the Ubuntu desktop (test version)
 A small island at the top of the screen that shows the time and opens on
 hover or click. This first test shows whether the island window works on
 your desktop; it has no other features yet.
CONTROL

mkdir -p "$root/artifacts"
out="$root/artifacts/islandx_${deb_version}_amd64.deb"
dpkg-deb --build --root-owner-group "$pkg" "$out"
echo "$out"
