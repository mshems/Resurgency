#!/usr/bin/env bash
# Builds a playable zip. Usage: ./build.sh windows   or   ./build.sh linux
# Needs Godot 4.8 (.NET) as "godot", its export templates, and the .NET 10 SDK.
set -euo pipefail
cd "$(dirname "$0")"
case "${1:-windows}" in
  windows) preset=Windows; file=Resurgency.exe ;;
  linux) preset=Linux; file=Resurgency.x86_64 ;;
  *) echo "Usage: ./build.sh windows|linux"; exit 2 ;;
esac
out="build/${1:-windows}"
rm -rf "$out"
mkdir -p "$out"
godot --headless --path game --export-release "$preset" "../$out/$file"
test -s "$out/$file"
find "$out" -name Resurgency.dll | grep -q . || { echo "Export failed: the game code is missing"; exit 1; }
# The config files ship beside the game so players can edit them.
cp -r game/config "$out/config"
(cd build && zip -qr "Resurgency-${1:-windows}.zip" "${1:-windows}")
echo "Built build/Resurgency-${1:-windows}.zip"
