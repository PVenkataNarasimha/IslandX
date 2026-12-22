#!/bin/bash
# Installs artifacts/IslandX-*.dmg and checks that the island starts, stays up on every page and closes; pictures go
# to artifacts/mac-pictures. For the CI and Release workflows: it puts the app in /Applications and writes its
# settings, so don't run it on your own Mac.
set -euo pipefail
cd "$(dirname "$0")/../.."
pictures="$PWD/artifacts/mac-pictures"
mkdir -p "$pictures"
disk=$(mktemp -d)
hdiutil attach -quiet -nobrowse -mountpoint "$disk" artifacts/IslandX-*-mac-"$([ "$(uname -m)" = arm64 ] && echo arm64 || echo x64)".dmg
cp -R "$disk/IslandX.app" /Applications/
hdiutil detach -quiet "$disk"
echo "On disk: $(du -sm /Applications/IslandX.app | cut -f1) MB"

app=/Applications/IslandX.app
island=$app/Contents/MacOS/islandx
data="$HOME/Library/Application Support/IslandX"
log=$(mktemp)
pid=

stopped() { cat "$log"; echo "::error::IslandX $1"; exit 1; }
memory() { echo "Memory $1: $(footprint "$pid" 2>/dev/null | sed -n 's/.*Footprint: \([0-9.]* [A-Z]*\).*/\1/p' | head -1), resident $(($(ps -o rss= -p "$pid") / 1024)) MB"; }
picture() { screencapture -x "$pictures/$1.png" 2>/dev/null || echo "No picture of $1."; }
# The way a user opens it.
start() {
    : > "$log"
    open --stdout "$log" --stderr "$log" "$app"
    for _ in $(seq 60); do grep -q "window at" "$log" && break; sleep 0.25; done
    grep -q "window at" "$log" || stopped "didn't open its window."
    pid=$(pgrep -x islandx) || stopped "stopped by itself."
}
close() {
    kill "$pid"
    for _ in $(seq 20); do kill -0 "$pid" 2>/dev/null || return 0; sleep 0.25; done
    stopped "didn't close when asked."
}

echo "== The first start"
start
sleep 4
picture first-start
close

echo "== Every page"
mkdir -p "$data"
echo '{ "SettingsVersion": 5, "ScreenTimeEnabled": true, "ClipboardHistoryEnabled": true, "LockKeysActivity": true, "AllowDrag": true }' > "$data/settings.json"
start
sleep 4
memory "at the start"
picture closed
for page in home controls music focus screentime notes calendar clipboard weather units system search; do
    "$island" "page.$page" || stopped "didn't open the page $page."
    sleep 1.5
    kill -0 "$pid" 2>/dev/null || stopped "stopped on the page $page."
    picture "$page"
done
# Only where the system lets a script type.
if osascript -e 'tell application "System Events" to keystroke "15% of 240"' 2>/dev/null; then
    sleep 1.5
    picture search-sum
fi
memory "with every page opened"
"$island" page.search # Closes it.
sleep 20
memory "closed again"
kill -0 "$pid" 2>/dev/null || stopped "stopped by itself."
echo "Processor time so far: $(ps -o time= -p "$pid" | tr -d ' ')"
close
cat "$log"
echo "Screen time: $(cat "$data/screentime.json" 2>/dev/null | tr -d '\n ' | cut -c1-300)"
