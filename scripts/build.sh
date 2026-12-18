#!/usr/bin/env bash
# Builds the mod into dist/sts2vr (the folder to copy into "<game>/mods/").
# Usage: scripts/build.sh [dir containing sts2.dll and 0Harmony.dll]   (default: ./refs)
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
refs="${1:-$root/refs}"
dotnet build "$root/src/Sts2Vr/sts2vr.csproj" -c Release -p:Sts2RefDir="$refs" -o "$root/dist/build" --nologo -v q
rm -rf "$root/dist/sts2vr" && mkdir -p "$root/dist/sts2vr"
cp "$root/dist/build/sts2vr.dll" "$root/src/Sts2Vr/sts2vr.json" "$root/dist/sts2vr/"
cp "$root/scripts/launch_vr.bat" "$root/dist/"
ls -la "$root/dist/sts2vr"
