#!/bin/bash
# Installs artifacts/IslandX-*.dmg and checks that the island starts, stays up and listens; pictures of its pages go
# to artifacts/mac-pictures. For the CI and Release workflows: it puts the app in /Applications.
set -euo pipefail
cd "$(dirname "$0")/../.."
pictures="$PWD/artifacts/mac-pictures"
mkdir -p "$pictures"
disk=$(mktemp -d)
hdiutil attach -quiet -nobrowse -mountpoint "$disk" artifacts/IslandX-*-mac-"$([ "$(uname -m)" = arm64 ] && echo arm64 || echo x64)".dmg
cp -R "$disk/IslandX.app" /Applications/
hdiutil detach -quiet "$disk"
echo "On disk: $(du -sm /Applications/IslandX.app | cut -f1) MB"

island=/Applications/IslandX.app/Contents/MacOS/islandx
log=$(mktemp)
"$island" > "$log" 2>&1 &
pid=$!
stopped() { cat "$log"; echo "::error::IslandX $1"; exit 1; }
memory() { echo "Memory $1: $(footprint "$pid" 2>/dev/null | sed -n 's/.*Footprint: \([0-9.]* [A-Z]*\).*/\1/p' | head -1), resident $(($(ps -o rss= -p "$pid") / 1024)) MB"; }
picture() { screencapture -x "$pictures/$1.png" 2>/dev/null || echo "No picture of $1."; }

sleep 8
kill -0 "$pid" 2>/dev/null || stopped "stopped by itself."
grep -q "window at" "$log" || stopped "didn't open its window."
memory "at the start"
picture start
for page in home controls music focus notes calendar clipboard weather units system search; do
    "$island" "page.$page" || stopped "didn't open the page $page."
    sleep 2
    kill -0 "$pid" 2>/dev/null || stopped "stopped on the page $page."
    picture "$page"
done
memory "with every page opened"
"$island" page.search # Closes it.
sleep 20
memory "closed again"
echo "Processor time so far: $(ps -o time= -p "$pid" | tr -d ' ')"
kill "$pid"
for _ in 1 2 3 4 5; do kill -0 "$pid" 2>/dev/null || break; sleep 1; done
kill -0 "$pid" 2>/dev/null && stopped "didn't close when asked."
cat "$log"
