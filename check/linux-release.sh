# In a fresh system: the older .deb, the new one over it while it runs, every page, and away again.
export DEBIAN_FRONTEND=noninteractive; bad=0
look(){ if eval "$2"; then echo "ok: $1"; else echo "BAD: $1"; bad=$((bad+1)); fi; }
apt-get update -qq; apt-get install -y -qq xvfb openbox xdotool xauth procps > /dev/null 2>&1
apt-get install -y ./debs/islandx_0.28.0_amd64.deb > old.txt 2>&1 || { tail -5 old.txt; echo "BAD: 0.28.0 doesn't install"; }
cat > /tmp/in.sh <<'IN'
bad=0; look(){ if eval "$2"; then echo "ok: $1"; else echo "BAD: $1"; bad=$((bad+1)); fi; }
openbox > /dev/null 2>&1 & sleep 1
export ISLANDX_DATA_DIR=/tmp/d; mkdir -p /tmp/d; echo '{"SettingsVersion": 5, "ClipboardHistoryEnabled": true, "ScreenTimeEnabled": true}' > /tmp/d/settings.json
echo '{"Notes":[{"Text":"kept","Updated":"2026-12-28T10:00:00+05:30"}]}' > /tmp/d/notes.json
start(){ islandx > /tmp/log 2>&1 & P=$!; for i in $(seq 100); do grep -q "window at" /tmp/log && break; sleep .1; done; sleep 2; }
start; look "0.28.0 runs" "kill -0 $P"
apt-get install -y ./debs/islandx_0.28.1_amd64.deb > /tmp/new.txt 2>&1; look "0.28.1 installs over it while it runs" "dpkg -s islandx | grep -q 'Version: 0.28.1'"
sleep 2; look "the running one goes on" "kill -0 $P"; kill $P; sleep 2
start; look "0.28.1 runs" "kill -0 $P"
for p in home controls music focus screentime notes calendar clipboard weather units system notifications search; do timeout 5 islandx page.$p > /tmp/o 2>&1 || { echo "BAD: page $p: $(cat /tmp/o)"; bad=$((bad+1)); }; sleep .8; kill -0 $P || { echo "BAD: ended at page $p"; bad=$((bad+1)); break; }; done
look "every page opened" "kill -0 $P"
for i in $(seq 40); do islandx page.home > /dev/null; islandx page.system > /dev/null; done; look "80 quick page changes" "kill -0 $P"
sleep 1; C1=$(awk '{print $14+$15}' /proc/$P/stat); xdotool key Escape; sleep 18; C1=$(awk '{print $14+$15}' /proc/$P/stat); sleep 15; C2=$(awk '{print $14+$15}' /proc/$P/stat)
echo "at rest after all: $(( (C2-C1)*40 )) ms processor a minute, $(awk '/^(VmRSS|RssAnon)/{printf "%s %d MB ", $1, $2/1024}' /proc/$P/status)"
kill $P; sleep 2; look "it closes" "! kill -0 $P 2>/dev/null"; look "the note is kept" "grep -q kept /tmp/d/notes.json"
echo 'not json {' > /tmp/d/settings.json; echo '[[[' > /tmp/d/notes.json; start; look "starts with broken files" "kill -0 $P"; ls /tmp/d | tr '\n' ' '; echo; kill $P; sleep 1
echo "output:"; grep -v "window at" /tmp/log | head; exit $bad
IN
xvfb-run -a -s "-screen 0 1920x1080x24" bash /tmp/in.sh || bad=$((bad+1))
apt-get purge -y -qq islandx > /dev/null 2>&1; look "uninstalled, nothing left" "[ ! -e /usr/lib/islandx ] && [ ! -e /usr/bin/islandx ] && [ ! -e /usr/share/applications/islandx.desktop ]"
echo "$bad bad"; exit $bad
