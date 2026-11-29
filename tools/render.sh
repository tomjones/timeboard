#!/usr/bin/env bash
# Renders the board offscreen to a PNG on the WSL side.
# Usage: tools/render.sh <out.png> [/render options...]
#        tools/render.sh out.png --theme light --width 1920 --height 1080
# Use RENDER_MODE=/render-config or /render-addzone to render the settings dialogs instead.
# Any existing <out.png> is removed first, so after a failed render (non-zero exit) there is no stale image.
set -euo pipefail

[ $# -ge 1 ] || { echo "usage: tools/render.sh <out.png> [options...]" >&2; exit 2; }
OUT="$1"; shift
mkdir -p "$(dirname "$OUT")"
rm -f "$OUT"
"$(dirname "$0")/tb.sh" "${RENDER_MODE:-/render}" "$(wslpath -w "$OUT")" "$@"
