# The island at rest, with settings opened and closed, and 20 seconds later.
export ISLANDX_DATA_DIR=$(mktemp -d); echo '{"SettingsVersion": 5}' > $ISLANDX_DATA_DIR/settings.json
openbox > /dev/null 2>&1 & W=$!
sleep 1; T=$(date +%s%N); islandx > log.txt 2>&1 & P=$!
for i in $(seq 500); do grep -q "window at" log.txt && break; sleep 0.02; done
echo "start $(( ($(date +%s%N)-T)/1000000 )) ms"
m(){ echo "$1: $(awk '/^(VmRSS|RssAnon)/{printf "%s %d MB ", $1, $2/1024}' /proc/$P/status) processor $(awk '{print ($14+$15)*10}' /proc/$P/stat) ms"; }
sleep 6; m "at rest"
timeout 5 islandx page.search; sleep 2; xdotool type "islandx settings"; sleep 1.5; xdotool key Return; sleep 4
w=$(xdotool search --pid $P --name ettings | tail -1); echo "settings window: ${w:-none}"; sleep 16; m "settings open"
for i in $(seq 25); do xdotool key --window $w Page_Down 2>/dev/null; done; sleep 1
xdotool key ctrl+w; sleep 1; echo "settings window now: $(xdotool search --onlyvisible --pid $P --name ettings | tail -1)"; sleep 3; m "closed"; sleep 20; m "20 s later"
kill -0 $P && echo "still runs"; cat log.txt; kill $P $W
