#!/usr/bin/env bash
# Runs every check: rules and network tests, the scripted course, a two-player match on a bad line, every sound, and a whole co-op round.
set -uo pipefail
cd "$(dirname "$0")"
logs=$(mktemp -d); port=7801; failed=0
dotnet build server --nologo -v q >/dev/null && dotnet build game/Resurgency.csproj --nologo -v q >/dev/null || { echo "Build failed"; exit 1; }
godot --headless --path game --import >/dev/null 2>&1
timeout 120 godot --headless --path game --fixed-fps 60 -- --selftest >"$logs/course" 2>&1 & course=$!
timeout 120 godot --headless --path game --fixed-fps 60 -- --soundcheck >"$logs/sound" 2>&1 & sound=$!
timeout 400 godot --headless --path game --fixed-fps 60 -- --assault --match depot --then market >"$logs/coop" 2>&1 & coop=$!
timeout 400 godot --headless --path game --fixed-fps 60 -- --assault --match market_skirmish --bots 32 --seconds 200 >"$logs/skirmish" 2>&1 & skirmish=$!
dotnet server/bin/Debug/net10.0/resurgency-server.dll --config game/config --port $port --password check --no-dummies --bad-line 50,2 >"$logs/server" 2>&1 & server=$!
# People as they are drawn on a real screen, going down. The other runs draw plain blocks.
timeout 200 godot --headless --path game --fixed-fps 30 -- --gallery --look day --low --bare --moves falls1 >"$logs/falls" 2>&1 & falls=$!
sleep 1
join() { timeout 70 godot --headless --path game -- --connect 127.0.0.1:$port --password check --name "$1" --netcheck "$1" >"$logs/$1" 2>&1; }
join runner & runner=$!
join hunter & hunter=$!
wait $course || failed=1
wait $sound || failed=1
wait $falls || failed=1
wait $runner || failed=1
wait $hunter || failed=1
wait $coop || failed=1
wait $skirmish || failed=1
for log in coop skirmish; do grep -h "^COOP" "$logs/$log" || failed=1; done
# Errors inside the game do not stop it, so look for them.
if grep -l "Exception" "$logs"/*; then failed=1; fi
kill $server; wait $server || failed=1
grep -E -h "^(FAIL|SELFTEST|SOUNDCHECK)" "$logs/course" "$logs/sound"; grep -h NETCHECK "$logs/runner" "$logs/hunter"
# On its own, so the timing test is not competing with three copies of the game.
dotnet test tests --nologo 2>&1 | tee "$logs/tests" | grep -E "Passed!|Failed" ; [ "${PIPESTATUS[0]}" = 0 ] || failed=1
[ $failed = 0 ] && echo "ALL CHECKS PASSED" || echo "SOMETHING FAILED, logs in $logs"
exit $failed
