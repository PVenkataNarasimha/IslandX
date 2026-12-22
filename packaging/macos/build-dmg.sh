#!/bin/bash
# Builds artifacts/IslandX-<version>-mac-<arm64|x64>.dmg. Run it on a Mac from anywhere, with the .NET 10 SDK:
#
#   packaging/macos/build-dmg.sh            for this Mac's own processor
#   packaging/macos/build-dmg.sh x64        for an Intel Mac (or arm64)
#
# The app brings its own .NET, so the person installing it needs nothing else. It is signed without an Apple
# developer account ("ad hoc"), so macOS asks before it is opened the first time: see README.md.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../.." && pwd)
version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$root/Directory.Build.props")
[ -n "$version" ] || { echo "No <Version> in Directory.Build.props." >&2; exit 1; }
processor=${1:-$([ "$(uname -m)" = arm64 ] && echo arm64 || echo x64)}

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
app="$work/dmg/IslandX.app/Contents"
mkdir -p "$app/Resources"
dotnet publish "$root/IslandX.Mac" -c Release -r "osx-$processor" --self-contained -o "$app/MacOS"
find "$app/MacOS" -name '*.pdb' -delete
sed "s/\$version\$/$version/" "$here/Info.plist" > "$app/Info.plist"

# The icon, in the sizes macOS wants.
icons="$work/islandx.iconset"
mkdir "$icons"
for size in 16 32 128 256; do
    sips -z $size $size "$root/packaging/linux/islandx.png" --out "$icons/icon_${size}x$size.png" > /dev/null
done
for size in 16 128; do
    cp "$icons/icon_$((size * 2))x$((size * 2)).png" "$icons/icon_${size}x$size@2x.png"
done
iconutil -c icns "$icons" -o "$app/Resources/islandx.icns"

# Its parts first, then the app around them.
find "$app/MacOS" -type f ! -name islandx -exec codesign --force --sign - {} +
codesign --force --sign - "$work/dmg/IslandX.app"
codesign --verify --strict "$work/dmg/IslandX.app"

ln -s /Applications "$work/dmg/Applications" # Drag the app onto it.
mkdir -p "$root/artifacts"
out="$root/artifacts/IslandX-$version-mac-$processor.dmg"
hdiutil create -quiet -ov -volname IslandX -srcfolder "$work/dmg" -format ULFO "$out"
echo "$out"
