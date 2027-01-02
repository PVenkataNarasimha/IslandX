#!/bin/bash
# Installs artifacts/IslandX-*.dmg and checks that the island starts, stays up on every page, takes and gives back
# the mouse and the keyboard, links with a phone, and closes; pictures go to artifacts/mac-pictures. For the CI and
# Release workflows: it puts the app in /Applications, writes its settings, and types and clicks, so don't run it on
# your own Mac.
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
failed=0

stopped() { cat "$log" "$log.errors"; echo "::error::IslandX $1"; exit 1; }
memory() { echo "Memory $1: $(footprint "$pid" 2>/dev/null | sed -n 's/.*Footprint: \([0-9.]* [A-Z]*\).*/\1/p' | head -1), resident $(($(ps -o rss= -p "$pid") / 1024)) MB"; }
picture() { screencapture -x "$pictures/$1.png" 2>/dev/null || echo "No picture of $1."; }
# The way a user opens it.
start() {
    rm -f "$log" "$log.errors"
    touch "$log" "$log.errors"
    open --stdout "$log" --stderr "$log.errors" "$app"
    for _ in $(seq 60); do grep -q "window at" "$log" && break; sleep 0.25; done
    grep -q "window at" "$log" || stopped "didn't open its window."
    pid=$(pgrep -x islandx) || stopped "stopped by itself."
}
close() {
    kill "$pid"
    for _ in $(seq 20); do kill -0 "$pid" 2>/dev/null || return 0; sleep 0.25; done
    stopped "didn't close when asked."
}

# GitHub's own program asks something in the middle of the screen, over every picture.
pkill -f UserNotificationCenter.app || true

echo "== The first start"
start
sleep 4
picture first-start
close

echo "== Every page"
mkdir -p "$data"
echo '{ "SettingsVersion": 5, "ScreenTimeEnabled": true, "ClipboardHistoryEnabled": true, "LockKeysActivity": true }' > "$data/settings.json"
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
memory "with every page opened"
"$island" page.search # Closes it.
sleep 1

echo "== As a user does it"
events() { osascript -e "tell application \"System Events\" to $1"; }
front() { lsappinfo info -only name "$(lsappinfo front)" | sed -n 's/.*="\(.*\)".*/\1/p'; }
# Goes on after a failure: one run shows all of them.
expect() {
    if [ "$2" = "$3" ]; then echo "ok: $1"; return; fi
    failed=$((failed + 1))
    picture "failed-$failed"
    echo "::error::Failed: $1. It is \"$2\", not \"$3\"."
}
# Only where the system lets a script use the keyboard and the mouse, as GitHub's Macs do.
if events 'key code 53' 2>/dev/null; then
    tools=$(mktemp -d)
    cat > "$tools/mouse.swift" <<'SWIFT'
// mouse <x> <y>: goes there. With "click" or "menu": and clicks. With another <x> <y>: drags it to there.
import CoreGraphics
import Foundation
let a = Array(CommandLine.arguments.dropFirst())
func post(_ type: CGEventType, _ x: Double, _ y: Double, _ button: CGMouseButton = .left) {
    CGEvent(mouseEventSource: nil, mouseType: type, mouseCursorPosition: CGPoint(x: x, y: y), mouseButton: button)?.post(tap: .cghidEventTap)
    usleep(60_000)
}
let (x, y) = (Double(a[0])!, Double(a[1])!)
post(.mouseMoved, x, y)
if a.count == 3 {
    let right = a[2] == "menu"
    post(right ? .rightMouseDown : .leftMouseDown, x, y, right ? .right : .left)
    post(right ? .rightMouseUp : .leftMouseUp, x, y, right ? .right : .left)
} else if a.count == 4 {
    let (toX, toY) = (Double(a[2])!, Double(a[3])!)
    post(.leftMouseDown, x, y)
    for i in 1...10 { post(.leftMouseDragged, x + (toX - x) * Double(i) / 10, y + (toY - y) * Double(i) / 10) }
    post(.leftMouseUp, toX, toY)
}
SWIFT
    swiftc "$tools/mouse.swift" -o "$tools/mouse"
    mouse() { "$tools/mouse" "$@"; }
    middle=$(($(sed -n 's/.*screen [-0-9]*, [-0-9]*, \([0-9]*\),.*/\1/p' "$log" | head -1) / 2))
    top=$(sed -n 's/.*window at [-0-9]*, \([-0-9]*\).*/\1/p' "$log" | head -1)
    echo "The island is at $middle, $top."

    # Another app's window under all of the island's own, see-through window.
    echo "text" > "$tools/below.txt"
    open -a TextEdit "$tools/below.txt"
    sleep 4
    events "tell process \"TextEdit\" to set position of window 1 to {0, $top}"
    events "tell process \"TextEdit\" to set size of window 1 to {$((middle * 2)), 600}"
    text() { events 'tell process "TextEdit" to get value of text area 1 of scroll area 1 of window 1' | tr -d '\n'; }
    events 'keystroke "a"'

    mouse "$middle" $((top + 14)) click
    sleep 1.5
    expect "a click opens the island, with the keyboard" "$(front)" IslandX
    events 'keystroke "15% of 240"'
    sleep 1.5
    picture typed-after-a-click
    events 'key code 53' # Esc
    mouse 60 $((top + 500))
    sleep 1.5
    expect "Esc gives the keyboard back to the app before" "$(front)" TextEdit
    events 'keystroke "b"'
    sleep 1
    expect "what was typed for the island stayed out of that app" "$(text)" "abtext"

    events 'set frontmost of process "Finder" to true'
    sleep 1
    mouse $((middle - 300)) $((top + 150)) click
    sleep 1
    expect "a click beside the island goes to the window below" "$(front)" TextEdit

    # Moves the island by its middle, and uses it there. Where it is, as parts of the screen: x and y.
    place() { tr -d ' \n' < "$data/settings.json" | sed -n 's/.*"Place":{"X":\([0-9.]*\),"Y":\([0-9.]*\)}.*/\1 \2/p'; }
    bottom=$(sed -n 's/.*work area [-0-9]*, \([-0-9]*\), [0-9]*, \([0-9]*\),.*/\1 \2/p' "$log" | head -1 | awk '{ print $1 + $2 }')
    near() { [ -n "$3" ] && awk -v a="$1 $2" -v b="$3 $4" 'BEGIN { split(a, p); split(b, q); dx = p[1] - q[1]; dy = p[2] - q[2]; exit !(dx * dx + dy * dy < 0.0016) }' && echo yes || echo no; }
    mouse "$middle" $((top + 14)) $((middle - 200)) $((bottom - 150))
    sleep 1
    picture dragged
    mouse 60 $((top + 200))
    sleep 2
    want="$(awk -v x=$((middle - 200)) -v w=$((middle * 2)) -v y=$((bottom - 150 - top)) -v h=$((bottom - top)) 'BEGIN { print x / w, y / h }')"
    echo "Dragged to: $(place), wanted: $want"
    expect "the island was dragged there" "$(near $want $(place))" yes
    expect "after dragging, the keyboard is the other app's again" "$(front)" TextEdit
    mouse $((middle - 200)) $((bottom - 150)) click
    sleep 1.5
    picture opened-there
    expect "a click opens it there, with the keyboard" "$(front)" IslandX
    events 'key code 53'
    mouse 60 $((top + 200))
    sleep 1.5
    mouse $((middle - 200)) $((bottom - 150)) "$middle" $((top + 14))
    mouse 60 $((top + 500))
    sleep 2
    expect "dragged back to the top's middle, it is as if never moved" "$(place)" ""

    mouse "$middle" $((top + 14)) menu
    sleep 1
    picture menu
    mouse 60 $((top + 500))
    events 'key code 53'
    sleep 1.5
    expect "Esc closes the menu and gives the keyboard back" "$(front)" TextEdit

    "$island" page.search
    sleep 1.5
    mouse "$middle" $((top + 14)) menu
    sleep 1
    picture menu-in-the-dashboard
    mouse 60 $((top + 500))
    events 'key code 53'
    sleep 1
    expect "after its menu, the open island still has the keyboard" "$(front)" IslandX
    events 'keystroke "7*6"'
    sleep 1
    picture typed-after-the-menu
    events 'key code 53'
    sleep 1.5
    expect "then Esc closes the island" "$(front)" TextEdit

    "$island" page.search
    sleep 1.5
    events 'keystroke "islandx settings"'
    sleep 1.5
    events 'key code 36' # Enter
    sleep 2.5
    picture settings
    expect "the settings are in front" "$(front)" IslandX
    events 'keystroke "w" using command down'
    sleep 1.5
    picture settings-closed
    expect "closing the settings gives the keyboard back" "$(front)" TextEdit

    # Typing fast: Enter comes right after the last letter, and the app takes the keyboard while the island still closes.
    search() {
        mouse "$middle" $((top + 14)) click
        sleep 1
        events "keystroke \"$1\""
        events 'key code 36'
        mouse 60 $((top + 500))
        sleep 4
    }
    search calculator
    picture opened-from-search
    expect "Search opens an app, in front" "$(front)" Calculator
    search textedit
    expect "and the next one" "$(front)" TextEdit
    search calculator
    expect "and the first one again" "$(front)" Calculator
    events 'keystroke "q" using command down'
    sleep 2
    expect "closed again, the app before has the keyboard, not the closed island" "$(front)" TextEdit

    echo "== A phone"
    dotnet publish tools/phone.cs -o "$tools/phone" --nologo -v q
    "$island" phone.pair # It turns the link on, too.
    sleep 3
    picture may-phones-find-this-mac
    events 'tell process "UserNotificationCenter" to click button "Allow" of window 1' || echo "macOS asked nothing."
    sleep 2
    name="IslandX on $(hostname -s)"
    # As the administrator, because macOS would ask about this program as well. The app shortens the name like this.
    sudo dns-sd -L "${name:0:60}" _islandx._tcp local. > "$tools/found" 2>&1 &
    sleep 3
    sudo pkill dns-sd || true
    cat "$tools/found"
    expect "phones find this Mac" "$(grep -o ':47811' "$tools/found" | head -1)" ":47811"
    "$tools/phone/phone" "from the phone" > "$tools/heard" 2>&1 &
    for _ in $(seq 40); do grep -q code: "$tools/heard" && break; sleep 0.25; done
    sleep 1.5
    picture pairing
    expect "the question about the phone is in front" "$(front)" IslandX
    events 'key code 48' # Tab, to "Don't pair".
    events 'key code 48' # To "Pair".
    events 'key code 49' # Space.
    sleep 2.5
    picture paired
    expect "after the answer, the keyboard is the other app's again" "$(front)" TextEdit
    expect "what the phone sends is on the clipboard here" "$(pbpaste)" "from the phone"
    printf 'from the Mac' | pbcopy
    sleep 2
    cat "$tools/heard"
    expect "the phone is paired" "$(grep paired: "$tools/heard")" "paired: pair-ok"
    expect "what is copied here is on the phone" "$(grep clip: "$tools/heard" | tail -1)" "clip: from the Mac"
    memory "with a phone linked"
    expect "nothing of all that was typed into the other app" "$(text)" "abtext"
    osascript -e 'quit app "TextEdit" saving no' 2>/dev/null || pkill -x TextEdit || true
    kill -0 "$pid" 2>/dev/null || stopped "stopped by itself."
else
    echo "::warning::This Mac lets no script use the keyboard: typing and clicking were not tried."
fi
sleep 20
memory "closed again"
kill -0 "$pid" 2>/dev/null || stopped "stopped by itself."
echo "Processor time so far: $(ps -o time= -p "$pid" | tr -d ' ')"
close
cat "$log" "$log.errors"
echo "Screen time: $(cat "$data/screentime.json" 2>/dev/null | tr -d '\n ' | cut -c1-300)"
[ "$failed" = 0 ] || { echo "$failed checks failed."; exit 1; }
