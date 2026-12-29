#!/usr/bin/env bash
set -eu
# Run under Xvfb at 1440x900 or larger. Never launch the working copy.
export LC_ALL=C.UTF-8
mkdir -p .test
dir=$(mktemp -d "$PWD/.test/screen.XXXXXXXX")
export TMPDIR="$dir"
cp "${1:-dist/linux-x64/Taiye}" "$dir/Taiye"
app="$dir/Taiye"
"$app" &
pid=$!
trap 'kill "$pid" 2>/dev/null || true' EXIT
win=$(timeout 16 xdotool search --sync --onlyvisible --pid "$pid" | tail -1)
test -n "$win"
xdotool windowfocus "$win"
timeout 6 "$app"  # Second instance must return without opening a new window.
shot() { xdotool mousemove 1 1; xdotool sleep 0.65; import -window "$win" "$dir/$1.png"; }
click() { xdotool mousemove --window "$win" "$1" "$2" click 1; }
xdotool sleep 4
shot main
click 54 744
shot general
click 387 270
shot model
xdotool key Escape
click 646 28
shot folded-camera
click 269 28
xdotool sleep 0.4
click 915 392
xdotool type "1+2"
click 215 28
shot folded-history
click 26 28
xdotool sleep 0.4
click 698 28
shot folded-chat
click 1205 28
shot history-only
click 1272 81
shot restored-camera
click 1324 81
shot restored
xdotool key ctrl+n
click 54 744
shot settings-again
for state in folded-history folded-chat history-only restored-camera restored settings-again; do
    if cmp -s "$dir/folded-camera.png" "$dir/$state.png"; then echo "Unexpected unchanged view: $state" >&2; exit 1; fi
done
printf "Screenshots: %s\n" "$dir"
