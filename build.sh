#!/usr/bin/env bash
# Builds dist/Timeboard.scr from WSL using the Windows .NET SDK.
# The source is mirrored into %TEMP%\timeboard-build because MSBuild is unreliable on \\wsl$ paths.
# Usage: ./build.sh [Release|Debug]
set -euo pipefail

ROOT="$(cd "$(dirname "$0")" && pwd)"
CONFIG="${1:-Release}"
DOTNET="/mnt/c/Program Files/dotnet/dotnet.exe"
WIN_TEMP="$(cd /mnt/c && /mnt/c/Windows/System32/cmd.exe /c 'echo %TEMP%' 2>/dev/null | tr -d '\r')" || true
[[ -n "$WIN_TEMP" && -d "$(wslpath "$WIN_TEMP" 2>/dev/null)" ]] ||
  { echo "build.sh: cannot resolve the Windows %TEMP% directory via /mnt/c/Windows/System32/cmd.exe (is WSL interop enabled?)" >&2; exit 1; }
BUILD_DIR="$(wslpath "$WIN_TEMP")/timeboard-build"

mkdir -p "$BUILD_DIR/src"
rsync -a --delete --exclude bin --exclude obj "$ROOT/src/" "$BUILD_DIR/src/"

cd "$BUILD_DIR/src/Timeboard"
"$DOTNET" build Timeboard.csproj -c "$CONFIG" -nologo -v minimal -clp:NoSummary

mkdir -p "$ROOT/dist"
cp "$BUILD_DIR/src/Timeboard/bin/$CONFIG/net48/Timeboard.scr" "$ROOT/dist/Timeboard.scr"
echo "Built $ROOT/dist/Timeboard.scr"
