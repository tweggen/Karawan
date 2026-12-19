#!/bin/bash
#
# The game scripts CI runs (KAR-533, docs/roadmap/done/HEADLESS-GAME-SCRIPTS.md §2.3): each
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
# KAR-559: the TALE NPC traces on, so a failing script's log says why an NPC did not do what the
# script waited for (CI's logs had only the timeout). Read by DebugFilter after the properties.
export JOYCE_DEBUG_CATEGORIES="${JOYCE_DEBUG_CATEGORIES:-taleentity}"

# Two lanes in parallel (KAR-541, S4b plan §2.7): the set outgrew the five minutes the owner set
# for the job (decision D4 of docs/roadmap/done/HEADLESS-GAME-SCRIPTS.md). Separate rwpaths, no
# ports, no writes under the repo - two game processes do not collide. A save and its load stay
# in one lane. Each lane records its failures in a file; the script waits for both.
run() {
    local name="$1"; shift
    local start=$(date +%s)
    local t="${SCRIPT_TIMEOUT:-$JOYCE_TEST_TIMEOUT}"
    if JOYCE_TEST_TIMEOUT="$t" timeout $((t + 60)) "$SCRIPT_DIR/run-game-script.sh" "$@" > "$LOG_DIR/$name.log" 2>&1; then
        echo "PASS  $name  $(( $(date +%s) - start )) s"
    else
        echo "FAIL  $name  $(( $(date +%s) - start )) s  - $(grep -m1 -oE '\[TEST\] [A-Z]+: .*' "$LOG_DIR/$name.log" || tail -n 1 "$LOG_DIR/$name.log")"
        echo "$name" >> "$LOG_DIR/.failed"
    fi
}

lane_a() {
    run startup-smoke          tests/startup-smoke.json
    run world-gen-smoke        tests/world-gen-smoke.json
    # Save in one process, restore in a second one on the same rwpath.
    local rw=$(mktemp -d)
    run narration-save         tests/narration-save.json "$rw"
    run narration-restore      tests/narration-restore-verify.json "$rw"
    rm -rf "$rw"
    run test-verbs-smoke       tests/game/test-verbs-smoke.json
    run ship-boarding          tests/game/ship-boarding.json   # KAR-572: getting in costs no health
    run walk-health            tests/game/walk-health.json     # KAR-575: walking costs no health
    run walk-car-hit           tests/game/walk-car-hit.json    # KAR-576: a moving car hitting the walker costs health
    run request-food-delivery  tests/game/request-food-delivery.json
    run tale-click-crowd       tests/game/tale-click-crowd.json
    # S4b T4: the racket - a walk-up, a refusal and its enforcer, a payment.
    SCRIPT_TIMEOUT=300 run tale-racket tests/game/tale-racket.json
    # S5-d: someone the player knows is pressed; an NPC who knows of it tells the player.
    run tale-rumour            tests/game/tale-rumour.json
    # S5-e2: the player drives a raider to the rival's place.
    run tale-sides-drive       tests/game/tale-sides-drive.json
    # KAR-585: a police officer hits back and does not run from the fight.
    run tale-police            tests/game/tale-police.json
    # KAR-588: a second officer within 40 m joins the fight (police backup).
    run tale-police-backup     tests/game/tale-police-backup.json
    # KAR-604 (combat C5): on touch the lock goes on by itself; the block and dodge buttons act.
    run tale-touch             tests/game/tale-touch.json
    # KAR-582: the follow camera sits about 13 m behind the hover and 6 m behind the walker.
    run camera-distance        tests/game/camera-distance.json
    # KAR-598: the fullscreen map open over the city the player left does not keep it populated.
    # Two cities generate, and the first must depopulate (60 s grace): own timeout.
    SCRIPT_TIMEOUT=420 run map-left-city tests/game/map-left-city.json
    # KAR-593: drink a flask, 100 cubes add one, a rest refills; the flasks survive a load.
    local rwf=$(mktemp -d)
    run flasks                 tests/game/flasks.json "$rwf"
    run flasks-load            tests/game/flasks-load-verify.json "$rwf"
    rm -rf "$rwf"
}

lane_b() {
    run request-lift-passenger tests/game/request-lift-passenger.json
    # Save during the ride in one process, load and finish it in a second one.
    local rw=$(mktemp -d)
    run request-lift-save      tests/game/request-lift-save.json "$rw"
    run request-lift-load      tests/game/request-lift-load-verify.json "$rw"
    rm -rf "$rw"
    # S4b: the fights, one process; two world generations contend on 4 vCPUs.
    SCRIPT_TIMEOUT=300 run tale-confront tests/game/tale-confront.json
    # S5-c: an NPC who knows the player walks up with its request; the player accepts.
    run tale-ask               tests/game/tale-ask.json
    run tale-feet              tests/game/tale-feet.json   # KAR-573: no NPC sunk below the pavement
    # S5-e: two groups at war; the player takes a side, and the rival finds out.
    run tale-sides             tests/game/tale-sides.json
    # S5-e3: the player teaches a named member of the rival a lesson.
    run tale-sides-fight       tests/game/tale-sides-fight.json
    # KAR-587: five punches put a fighter down; it gets up and resumes its routine.
    run tale-fight-down        tests/game/tale-fight-down.json
    # KAR-602 (combat C3): block until the guard breaks, then parry and riposte.
    run tale-guard             tests/game/tale-guard.json
    # KAR-567 (S6-b): standing is per city; a city the player left 14 days ago thinks less of them.
    # Two cities generate, and the first must depopulate (its fragments go, then 60 s): own timeout.
    SCRIPT_TIMEOUT=420 run tale-two-cities tests/game/tale-two-cities.json
    # KAR-591: rest at a polytope, lose a fight, wake there; the rest point survives a load.
    local rwr=$(mktemp -d)
    run rest-respawn           tests/game/rest-respawn.json "$rwr"
    run rest-respawn-load      tests/game/rest-respawn-load-verify.json "$rwr"
    rm -rf "$rwr"
}

rm -f "$LOG_DIR/.failed"
lane_a & pid_a=$!
lane_b & pid_b=$!
wait $pid_a
wait $pid_b

[ ! -s "$LOG_DIR/.failed" ]
