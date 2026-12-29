#!/usr/bin/env bash
set -eu
cd "$(dirname "$0")"
app=dist/linux-x64/Taiye
if [[ ! -x "$app" ]]; then bash publish.sh linux-x64; fi
export DOTNET_BUNDLE_EXTRACT_BASE_DIR="$PWD/.sdk/bundles"
# Respect existing IME selections. Wayland sessions can omit the X11 variables.
if [[ -z ${AVALONIA_IM_MODULE:-}${GTK_IM_MODULE:-}${QT_IM_MODULE:-}${XMODIFIERS:-} ]] && command -v busctl >/dev/null; then
    has_owner() {
        [[ $(busctl --user --timeout=1 call org.freedesktop.DBus /org/freedesktop/DBus org.freedesktop.DBus NameHasOwner s "$1" 2>/dev/null) == "b true" ]]
    }
    if has_owner org.fcitx.Fcitx5; then export AVALONIA_IM_MODULE=fcitx5
    elif has_owner org.freedesktop.IBus; then export AVALONIA_IM_MODULE=ibus
    fi
fi
exec "$app" --dev-config
