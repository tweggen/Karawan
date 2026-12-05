#!/bin/bash
#
# The game scripts CI runs (KAR-533, docs/roadmap/proposed/HEADLESS-GAME-SCRIPTS.md §2.3): each
# one headless through tests/run-game-script.sh, its log kept under $LOG_DIR, one line per script,
# exit 1 if any failed. Build first: dotnet build Karawan/Karawan.csproj (and the asset bake).
#
# The lift scripts joined once the bugs they found were fixed: KAR-534 (hull assertion),
# KAR-535 (spawn heat map), KAR-536 (drifting kinematic bodies), KAR-537 (a save made during a
# quest crashed on load).
#
# Usage: ./tests/run-game-scripts-ci.sh [log dir]
#

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
PROJECT_DIR="$(cd "$SCRIPT_DIR/.." && pwd)"
cd "$PROJECT_DIR"

LOG_DIR="${1:-$PROJECT_DIR/game-script-logs}"
mkdir -p "$LOG_DIR"
# The plan's budget: 3 min per script; world generation alone takes tens of seconds.
export JOYCE_TEST_TIMEOUT="${JOYCE_TEST_TIMEOUT:-180}"

failed=0
run() {
    local name="$1"; shift
    local start=$(date +%s)
    if timeout $((JOYCE_TEST_TIMEOUT + 60)) "$SCRIPT_DIR/run-game-script.sh" "$@" > "$LOG_DIR/$name.log" 2>&1; then
        echo "PASS  $name  $(( $(date +%s) - start )) s"
    else
        echo "FAIL  $name  $(( $(date +%s) - start )) s  - $(grep -m1 -oE '\[TEST\] [A-Z]+: .*' "$LOG_DIR/$name.log" || tail -n 1 "$LOG_DIR/$name.log")"
        failed=1
    fi
}

run startup-smoke          tests/startup-smoke.json
run world-gen-smoke        tests/world-gen-smoke.json

# Save in one process, restore in a second one on the same rwpath.
RW=$(mktemp -d)
run narration-save         tests/narration-save.json "$RW"
run narration-restore      tests/narration-restore-verify.json "$RW"
rm -rf "$RW"

run test-verbs-smoke       tests/game/test-verbs-smoke.json
run request-food-delivery  tests/game/request-food-delivery.json
run request-lift-passenger tests/game/request-lift-passenger.json
run tale-click-crowd       tests/game/tale-click-crowd.json

# Save during the ride in one process, load and finish it in a second one.
RW=$(mktemp -d)
run request-lift-save      tests/game/request-lift-save.json "$RW"
run request-lift-load      tests/game/request-lift-load-verify.json "$RW"
rm -rf "$RW"

exit $failed
