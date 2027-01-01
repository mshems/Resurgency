#!/usr/bin/env bash
# Builds a zip to share. Usage: ./build.sh windows | linux | server
# Needs Godot 4.8 (.NET) as "godot", its export templates, and the .NET 10 SDK.
set -euo pipefail
cd "$(dirname "$0")"
version=$(dotnet msbuild net -getProperty:Version)
case "${1:-windows}" in
  windows) preset=Windows; file=Resurgency.exe ;;
  linux) preset=Linux; file=Resurgency.x86_64 ;;
  server)
    rm -rf build/server
    dotnet publish server --nologo -v q -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true -p:DebugType=none -o build/server
    cp -r game/config build/server/config
    cp server/resurgency.service build/server/
    tar -czf "build/Resurgency-$version-server-linux.tar.gz" -C build server
    echo "Built build/Resurgency-$version-server-linux.tar.gz"
    exit 0 ;;
  *) echo "Usage: ./build.sh windows|linux|server"; exit 2 ;;
esac
out="build/${1:-windows}"
rm -rf "$out"
mkdir -p "$out"
godot --headless --path game --export-release "$preset" "../$out/$file"
test -s "$out/$file"
find "$out" -name Resurgency.dll | grep -q . || { echo "Export failed: the game code is missing"; exit 1; }
# The config files ship beside the game so players can edit them.
cp -r game/config "$out/config"
(cd build && zip -qr "Resurgency-$version-${1:-windows}.zip" "${1:-windows}")
echo "Built build/Resurgency-$version-${1:-windows}.zip"
