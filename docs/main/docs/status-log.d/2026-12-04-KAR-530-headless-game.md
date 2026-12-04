### 2026-12-04 — KAR-530 (headless game H-a): the real game without a window, for test scripts

- **What:** `Karawan --headless` (or `JOYCE_HEADLESS=1`) boots the real game - the same scenes,
  world generation, narration, quests and TALE - without a window, a renderer or sound, and ends
  with its test script's result (docs/roadmap/proposed/HEADLESS-GAME-SCRIPTS.md §2.1). It refuses
  to run without a script (exit 2: nothing else would end it).
  - `Engine.IsHeadless`, from the GlobalSetting `joyce.Headless` that the launcher sets, skips
    collecting render data - the one GL seam on the logical thread. Not `Engine.SetHeadless()`,
    which only switches off the logical-thread asserts.
  - The launcher uses `EasyCreateHeadless`, runs the logical thread only
    (`ExecuteLogicalThreadOnly` + `CallOnPlatformAvailable`), waits for `TestDriverModule`
    (`JOYCE_TEST_TIMEOUT`, default 300 s) and exits with its code.
  - `Boom.NullSoundAPI` / `NullSound`: nothing plays, nothing is null, OpenAL never loads.
  - The three backend calls that assumed a window (`_setMouseEnabled`, `_setKeyboardEnabled`,
    the view rectangle) are guarded; headless the view is 320×200.
  - `debug.option.fastStart`: 200 ms to the root scene, 400 ms to kickoff (distinct: the
    timeline keys actions by time).
- **`tests/run-game-script.sh <script> [rwpath]`** runs one game script headless.
- **Measured:** startup-smoke 15 s, world-gen-smoke 7 s, narration-save 17 s +
  narration-restore-verify 12 s (two processes, one rwpath) - all PASS, no display, no exception,
  no GL call.
- **Found on the way:** `narration-save.json` had not passed since KAR-511 (#221), in the windowed
  game too - it injected key presses without releases, and the dialogue select gate swallows a
  press not released since the node appeared. It now injects `input.key.released` after each
  press. Unnoticed because the game smoke scripts never ran in CI - what KAR-528 closes.
- **Next:** H-b (KAR-528) test verbs and reported events, H-c the scripts and the CI job.
- **Gates:** xUnit outside `engine.streets` 1442; TALE 133/133.
