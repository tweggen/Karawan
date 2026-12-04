#!/bin/bash
#
# Run one game test script in the HEADLESS game (KAR-530,
# docs/roadmap/proposed/HEADLESS-GAME-SCRIPTS.md): the real game without a window, a renderer
# or sound, ending with the script's result. No display needed; this is what CI runs.
#
# Usage:
#   ./tests/run-game-script.sh tests/startup-smoke.json [rwpath]
#
# The script path is relative to models/. An rwpath may be given to share a save between two
# runs (save in the first, restore in the second); otherwise a fresh one is used and removed.
# Build first: dotnet build Karawan/Karawan.csproj
#

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
PROJECT_DIR="$(cd "$SCRIPT_DIR/.." && pwd)"
cd "$PROJECT_DIR"

TEST_SCRIPT="$1"
if [ -z "$TEST_SCRIPT" ]; then
    echo "Usage: $0 <script relative to models/> [rwpath]"
    exit 2
fi

if [ -n "$2" ]; then
    RWPATH="$2"
    mkdir -p "$RWPATH"
else
    RWPATH=$(mktemp -d)
    trap 'rm -rf "$RWPATH"' EXIT
fi

echo "=== $TEST_SCRIPT (headless, rwpath $RWPATH) ==="
START=$(date +%s)
JOYCE_TEST_SCRIPT="$TEST_SCRIPT" JOYCE_TEST_TIMEOUT="${JOYCE_TEST_TIMEOUT:-300}" \
    dotnet run --no-build --project Karawan/Karawan.csproj -- --headless \
        --rwpath "$RWPATH" \
        --setting debug.option.autoLogin=local \
        --setting debug.option.fastStart=true
EXIT_CODE=$?
echo "=== $TEST_SCRIPT: exit $EXIT_CODE after $(( $(date +%s) - START )) s ==="
exit $EXIT_CODE
