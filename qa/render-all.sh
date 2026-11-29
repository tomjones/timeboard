#!/usr/bin/env bash
# Renders the QA matrix into qa/renders using tools/render.sh and the test settings in qa/settings.
# Usage: qa/render-all.sh [filter-substring]
# Exits 1 if any render failed (its error is kept in qa/renders/<name>.err; render.sh leaves no stale PNG).
set -uo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
R="$ROOT/tools/render.sh"
OUT="$ROOT/qa/renders"
SET="$ROOT/qa/settings"
UTC="2026-10-04T14:37:52Z"
NIGHT="2026-10-04T23:52:07Z"   # NY 19:52, London 00:52 next day, Tokyo 08:52 next day: straddles midnight
FILTER="${1:-}"
FAILS=0

s() { wslpath -w "$SET/$1"; }

render() { # name, args...
    local name="$1"; shift
    [[ -n "$FILTER" && "$name" != *"$FILTER"* ]] && return 0
    if "$R" "$OUT/$name.png" "$@" > /dev/null 2> "$OUT/$name.err"; then
        rm -f "$OUT/$name.err"; echo "ok   $name"
    else
        rm -f "$OUT/$name.png"; FAILS=$((FAILS+1))
        echo "FAIL $name: $(cat "$OUT/$name.err")"
    fi
}

mkdir -p "$OUT"

render dark-default         --settings "$(s defaults.json)" --utc "$UTC"
render dark-default-12h     --settings "$(s defaults-12h.json)" --utc "$UTC"
render light-default        --settings "$(s light.json)" --utc "$UTC"
render light-default-12h    --settings "$(s light-12h.json)" --utc "$UTC"
render all-columns-dark     --settings "$(s all-columns.json)" --utc "$UTC"
render all-columns-light    --settings "$(s all-columns-light.json)" --utc "$UTC"
render all-columns-midnight --settings "$(s all-columns.json)" --utc "$NIGHT"
render dark-midnight        --settings "$(s defaults-12h.json)" --utc "$NIGHT"
render minimal              --settings "$(s minimal.json)" --utc "$UTC"
render empty-zones          --settings "$(s empty-zones.json)" --utc "$UTC"
render qhd-scale1_5         --settings "$(s defaults-12h.json)" --utc "$UTC" --width 2560 --height 1440 --scale 1.5
render uhd-3840             --settings "$(s all-columns.json)" --utc "$UTC" --width 3840 --height 2160
render portrait             --settings "$(s defaults-12h.json)" --utc "$UTC" --width 1080 --height 1920
render portrait-all         --settings "$(s all-columns.json)" --utc "$UTC" --width 1080 --height 1920
render labels-dark          --settings "$(s unicode-labels.json)" --utc "$UTC" --width 1600 --height 900
render labels-light         --settings "$(s unicode-labels.json)" --utc "$UTC" --width 1600 --height 900 --theme light

render sunmoon-dark         --settings "$(s sunmoon.json)" --utc "$UTC"
render sunmoon-light        --settings "$(s sunmoon-light.json)" --utc "$UTC"
render sunmoon-flip         --settings "$(s sunmoon.json)" --utc "$UTC" --flip 0.35
render plain-headers        --settings "$(s plain-headers.json)" --utc "$UTC"
render ultrawide            --settings "$(s defaults-12h.json)" --utc "$UTC" --width 1720 --height 720 --scale 2
render ultrawide-minimal    --settings "$(s minimal.json)" --utc "$UTC" --width 3440 --height 1440
for f in 1 2 3 4 5 6 7; do
    render "font-$f-dark"   --settings "$(s font-$f.json)" --utc "$UTC"
    render "font-$f-light"  --settings "$(s font-$f.json)" --utc "$UTC" --theme light --width 1280 --height 720
done

for p in 0.15 0.35 0.5 0.65 0.9; do
    render "flip-$p-dark"   --settings "$(s minimal.json)" --utc "$UTC" --width 1280 --height 720 --flip "$p"
    render "flip-$p-light"  --settings "$(s minimal.json)" --utc "$UTC" --width 1280 --height 720 --flip "$p" --theme light
done
render flip-0.35-dark-1080  --settings "$(s defaults-12h.json)" --utc "$UTC" --flip 0.35

render preview              --settings "$(s defaults-12h.json)" --utc "$UTC" --preview
render preview-scale2       --settings "$(s defaults-12h.json)" --utc "$UTC" --preview --width 152 --height 112 --scale 2
render preview-light        --settings "$(s light-12h.json)" --utc "$UTC" --preview
render preview-all          --settings "$(s all-columns.json)" --utc "$UTC" --preview --scale 2

RENDER_MODE=/render-config  render config           --settings "$(s defaults-12h.json)" --utc "$UTC"
RENDER_MODE=/render-config  render config-appearance --settings "$(s defaults-12h.json)" --utc "$UTC" --page appearance
RENDER_MODE=/render-config  render config-behavior  --settings "$(s defaults-12h.json)" --utc "$UTC" --page behavior
RENDER_MODE=/render-config  render config-appearance-light --settings "$(s light-12h.json)" --utc "$UTC" --page appearance
RENDER_MODE=/render-config  render config-appearance-min --settings "$(s defaults-12h.json)" --utc "$UTC" --page appearance --width 736 --height 560
RENDER_MODE=/render-config  render config-all       --settings "$(s all-columns.json)" --utc "$UTC"
RENDER_MODE=/render-config  render config-empty     --settings "$(s empty-zones.json)" --utc "$UTC"
RENDER_MODE=/render-config  render config-scale1_5  --settings "$(s defaults-12h.json)" --utc "$UTC" --scale 1.5
RENDER_MODE=/render-config  render config-tall       --settings "$(s defaults-12h.json)" --utc "$UTC" --height 1180
RENDER_MODE=/render-config  render config-light-tall --settings "$(s light-12h.json)" --utc "$UTC" --height 1180
RENDER_MODE=/render-config  render config-min       --settings "$(s defaults-12h.json)" --utc "$UTC" --width 736 --height 560  # window minimum
RENDER_MODE=/render-config  render config-short     --settings "$(s defaults-12h.json)" --utc "$UTC" --width 736 --height 420  # small work area
RENDER_MODE=/render-addzone render addzone-to       --settings "$(s defaults-12h.json)" --query "to"
RENDER_MODE=/render-addzone render addzone-empty    --settings "$(s defaults-12h.json)"
RENDER_MODE=/render-addzone render addzone-none     --settings "$(s defaults-12h.json)" --query "zzqx"
RENDER_MODE=/render-addzone render addzone-saopaulo --settings "$(s defaults-12h.json)" --query "sao"
RENDER_MODE=/render-addzone render addzone-min      --settings "$(s defaults-12h.json)" --query "to" --width 444 --height 400  # window minimum

[[ $FAILS -eq 0 ]] || { echo "$FAILS render(s) failed" >&2; exit 1; }
