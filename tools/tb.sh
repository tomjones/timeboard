#!/usr/bin/env bash
# Runs the most recent Windows-side Release build of Timeboard.scr with the given arguments.
# The mode switch must come first, and only the offscreen modes are allowed: /render, /render-config,
# /render-addzone and /selftest. Everything else (no arguments, /s, /w, /c, /p, or a typo such as --selftest
# or /rendr, which Timeboard treats as Configure) would open UI on the real desktop and can write the real
# settings; set TB_ALLOW_INTERACTIVE=1 to run it anyway.
# The other arguments are passed through verbatim, so file paths must be Windows paths (use `wslpath -w`).
# Example: tools/tb.sh /selftest
set -euo pipefail

# Same rules as Timeboard's parser for the first argument: surrounding whitespace is ignored, "/" or "-",
# any case, and an optional ":value" suffix.
switch="$(printf '%s' "${1:-}" | sed -E 's/^[[:space:]]+//; s/[[:space:]]+$//; s/:.*//' | tr '[:upper:]' '[:lower:]')"
case "$switch" in
  /render | -render | /render-config | -render-config | /render-addzone | -render-addzone | /selftest | -selftest) ;;
  *)
    if [ "${TB_ALLOW_INTERACTIVE:-0}" != 1 ]; then
      echo "tb.sh: refusing '${1-<no arguments>}': the first argument must be /render, /render-config, /render-addzone or /selftest (set TB_ALLOW_INTERACTIVE=1 to override)" >&2
      exit 2
    fi
    ;;
esac

WIN_TEMP="$(cd /mnt/c && /mnt/c/Windows/System32/cmd.exe /c 'echo %TEMP%' 2>/dev/null | tr -d '\r')" || true
[[ -n "$WIN_TEMP" && -d "$(wslpath "$WIN_TEMP" 2>/dev/null)" ]] ||
  { echo "tb.sh: cannot resolve the Windows %TEMP% directory via /mnt/c/Windows/System32/cmd.exe (is WSL interop enabled?)" >&2; exit 1; }
EXE="$(wslpath "$WIN_TEMP")/timeboard-build/src/Timeboard/bin/Release/net48/Timeboard.scr"
[ -f "$EXE" ] || { echo "No build found at $EXE; run ./build.sh first" >&2; exit 1; }
exec "$EXE" "$@"
