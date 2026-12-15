#!/bin/bash
# Installs artifacts/islandx_*_amd64.deb and checks that the island starts and stays up on a virtual
# screen. For the CI and Release workflows: it installs packages with sudo, so don't run it on your own PC.
set -euo pipefail
cd "$(dirname "$0")/../.."
sudo apt-get update -qq
sudo apt-get install -y -qq xvfb ./artifacts/islandx_*_amd64.deb
log=$(mktemp)
code=0
timeout 15 xvfb-run -a islandx > "$log" 2>&1 || code=$?
cat "$log"
# 124: still running when the time was up, as it should be.
[ "$code" = 124 ] || { echo "::error::IslandX stopped by itself (exit code $code)."; exit 1; }
grep -q "window at" "$log" || { echo "::error::The island's window didn't open."; exit 1; }
