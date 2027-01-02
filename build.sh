#!/usr/bin/env bash
# Builds a zip to share. Usage: ./build.sh windows | linux | mac | server
# Needs Godot 4.8 (.NET) as "godot", its export templates, and the .NET 10 SDK.
# For mac also rcodesign (cargo install apple-codesign), which signs without a Mac. Apple silicon runs nothing unsigned.
set -euo pipefail
cd "$(dirname "$0")"
version=$(dotnet msbuild net -getProperty:Version)
case "${1:-windows}" in
  windows) preset=Windows; file=Resurgency.exe ;;
  linux) preset=Linux; file=Resurgency.x86_64 ;;
  mac) preset=macOS; file=Resurgency.app; command -v rcodesign >/dev/null || { echo "Needs rcodesign"; exit 1; } ;;
  server)
    rm -rf build/server
    dotnet publish server --nologo -v q -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true -p:DebugType=none -o build/server
    cp -r game/config build/server/config
    cp server/resurgency.service build/server/
    tar -czf "build/Resurgency-$version-server-linux.tar.gz" -C build server
    echo "Built build/Resurgency-$version-server-linux.tar.gz"
    exit 0 ;;
  *) echo "Usage: ./build.sh windows|linux|mac|server"; exit 2 ;;
esac
out="build/${1:-windows}"
rm -rf "$out"
mkdir -p "$out"
godot --headless --path game --export-release "$preset" "../$out/$file"
test -e "$out/$file"
find "$out" -name Resurgency.dll | grep -q . || { echo "Export failed: the game code is missing"; exit 1; }
# The config files ship beside the game so players can edit them.
if [ "${1:-windows}" = mac ]; then
  # Inside the app, and before signing it, which covers everything in there.
  cp -r game/config "$out/$file/Contents/Resources/config"
  sed -i "s|<string>1.0.0</string>|<string>$version</string>|" "$out/$file/Contents/Info.plist"
  rcodesign sign "$out/$file"
else
  cp -r game/config "$out/config"
fi
(cd build && zip -qry "Resurgency-$version-${1:-windows}.zip" "${1:-windows}")
echo "Built build/Resurgency-$version-${1:-windows}.zip"
