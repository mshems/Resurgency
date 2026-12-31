#!/usr/bin/env bash
# Runs every check: rules and network tests, the scripted course, and a two-player match on a bad line.
set -uo pipefail
cd "$(dirname "$0")"
logs=$(mktemp -d); port=7801; failed=0
dotnet build server --nologo -v q >/dev/null && dotnet build game/Resurgency.csproj --nologo -v q >/dev/null || { echo "Build failed"; exit 1; }
[ -d game/.godot/imported ] || [ -d game/.godot/editor ] || godot --headless --path game --import >/dev/null 2>&1
timeout 120 godot --headless --path game --fixed-fps 60 -- --selftest >"$logs/course" 2>&1 & course=$!
dotnet server/bin/Debug/net10.0/resurgency-server.dll --config game/config --port $port --password check --no-dummies --bad-line 50,2 >"$logs/server" 2>&1 & server=$!
sleep 1
join() { timeout 70 godot --headless --path game -- --connect 127.0.0.1:$port --password check --name "$1" --netcheck "$1" >"$logs/$1" 2>&1; }
join runner & runner=$!
join hunter & hunter=$!
wait $course || failed=1
wait $runner || failed=1
wait $hunter || failed=1
kill $server; wait $server || failed=1
grep -E "^(FAIL|SELFTEST)" "$logs/course"; grep -h NETCHECK "$logs/runner" "$logs/hunter"
# On its own, so the timing test is not competing with three copies of the game.
dotnet test tests --nologo 2>&1 | tee "$logs/tests" | grep -E "Passed!|Failed" ; [ "${PIPESTATUS[0]}" = 0 ] || failed=1
[ $failed = 0 ] && echo "ALL CHECKS PASSED" || echo "SOMETHING FAILED, logs in $logs"
exit $failed
