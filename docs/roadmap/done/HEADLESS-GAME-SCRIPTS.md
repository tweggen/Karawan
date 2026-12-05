# Headless game scripts: quests and dialogues under test, in CI (plan)

> KAR-528. **Status:** **done 2026-12-05** - H-a #242, H-b #244, H-c #246 + #250, H-d (this move);
> the scripts found KAR-534…538 on the way (§2.3 as built). Was: draft; **review GREEN** (Fable, round 3, 2026-12-04; rounds 1–2 YELLOW, all findings worked in, §8); owner decisions D1–D4 taken 2026-12-04 as recommended (§4) · **Written:** 2026-12-04 · Line references are from
> `origin/master` at `4c986610`.

Game-layer flows cannot be tested by a script today: a TALE NPC offering a request in
conversation, accepting it, the request quest's phases, the lift passenger and its handover,
saving and loading mid-quest. S3-e (KAR-508) and the lift passenger (KAR-527) left exactly these
to the owner's in-game check. This plan makes them scriptable, headless, and part of CI.

## 1. What the code does today

1. **TestRunner boots without a renderer and without the game.** `Platform.EasyCreateHeadless`
   sets no window backend (`Splash.OpenGL/Platform.cs:959-970`, `:731`): no window, no GL
   (`GlThreeD._gl` stays null, `_getGL()` throws, `GlThreeD.cs:48-56`). `TestRunnerMain` activates
   only `TestDriverModule` (`TestRunner/TestRunnerMain.cs:214-215`) and the TALE DES on a thread;
   it never calls `Loader.StartGame()`, so the root module `nogame.Main`, the scene sequencer,
   narration, quests and the player never exist. No world (`SetupMetaGen`), no sound API (the
   csproj has no Boom.OpenAL).
2. **The real game needs a window.** `DesktopMain` creates an SDL3 window with its GL context
   (`Karawan/DesktopMain.cs:214-224`), registers `Boom.OpenAL.API` (`:249`), and starts the game
   (`:252`). Main → logos scene → (with `debug.option.autoLogin=local`) preload, offline game
   state → loading → root scene → kickoff (`MainPlayModule`, the player).
3. **What breaks without GL:** once a main scene exists, every logical frame collects render
   data (`Engine.cs:737-744`) and creates meshes and animation entries through `GlThreeD`, which
   calls `_getGL()` (`GlThreeD.cs:704-708, :733-741`). Texture, renderbuffer and shader uploads
   only run from the render path, which nothing drives headless. This is the "graphics context
   issue" the archived decision mentions (`docs/tale/archive/TALE_TESTS_QUICK_START.md:388-393`).
4. **What breaks without audio:** `nogame.Main` (`Main.cs:70`), the logos and root scenes,
   `Narration` (`:701`), `HoverModule` (`:178`), `DriveCarCollisionsController` (`:213-221`),
   `PlingPlayer` (`:38-43`) and `Boom/Jukebox` (`:68`) call `I.Get<Boom.ISoundAPI>()`, and several
   dereference the `ISound` it hands out (`.Volume`). There is no null implementation. OpenAL's
   natives load lazily on the first P/Invoke (`OpenALNative.cs:29-36`), so a sound API that never
   calls OpenAL needs none.
4b. **The platform without a backend is half-guarded.** `Engine.Execute()` calls
   `_platform.Execute()` (`Engine.cs:877`), which dereferences `_backend` (`Platform.cs:705-709`); a
   logical frame runs only once `_platformIsAvailable` is set, which only the window's load
   handler does (`Platform.cs:468`; `Engine.cs:1010, 1072`). `_setMouseEnabled` (`:341`),
   `_setKeyboardEnabled` (`:362`) and `_getActualViewRectangle` (`:242`, which falls back to
   `_backend.Size`) are unguarded; `SetFullscreen` (`:96-99`) is. TestRunner avoids all of it
   with `ExecuteLogicalThreadOnly()` + `CallOnPlatformAvailable()` and waits for its script
   (`TestRunnerMain.cs:377-394`). `Engine.SetHeadless()` (`:1243-1246`) is not a headless switch:
   it only marks the engine single-threaded, which disables the logical-thread asserts.
5. **What does not need a display:** input (events only come from backend callbacks, and
   `inject` pushes them directly), the OSD (SkiaSharp renders to a CPU framebuffer,
   `osd/Display.cs:104-121`), saving (`builtin.SaveGame.TriggerSave`, `Saver.cs:84-101`, already
   injected by `narration-save.json`) and loading (only at startup; the existing save/restore
   test runs two processes on one `--rwpath`).
6. **The scene sequence is gated by wall-clock timeline offsets** (+4.7 s to root, +9.7 s to
   kickoff) from a `DateTime.Now` marker; `engine.Turbo` does not shorten them.
7. **ScriptRunner** (`ExpectEngine/ScriptRunner.cs:57-64`) has `expect` (type, code or
   `codeMatches`, count, timeout), `inject` (type and code only), `sleep`, and `action: "quit"`.
   Injecting `input.key.pressed` with a digit already picks a dialogue option
   (`Narration.cs:373-380`; `narration-save.json` does it). ExpectEngine is deliberately
   host-agnostic. There is no way to start a conversation with a chosen NPC, place the player,
   or see a request quest's phase or the passenger: conversations start through `<interact>`
   while an NPC is in range (`ANearbyBehavior.cs:146-167`); `tale.request.accept` is a narration
   event descriptor, not an EventQueue event (`TaleModule.cs:430-452`); the request quest pushes
   only `quest.triggered` (`RequestQuestCreator.cs:29`).
8. **CI** (`.github/workflows/ci.yml`, ubuntu-24.04, ~4 min) builds, bakes and runs xUnit
   (`Category!=Perf`). Neither the TALE TestRunner suite nor the game smoke scripts run there; no
   xvfb or software GL anywhere in the repo.

## 2. Approach

**A headless game mode, switched on explicitly.** The real launcher boots the real game - the
same modules, scenes, world generation, narration, quests and TALE - with the renderer and the
sound replaced by do-nothing implementations. Not a second boot path to keep in step, and no GPU
emulation in CI.

### 2.1 The headless game (H-a)

- `Karawan --headless` (also `JOYCE_HEADLESS=1`): `EasyCreateHeadless` instead of the SDL3 window;
  the same configuration as today (`--rwpath`, `--setting`, `JOYCE_TEST_SCRIPT`,
  `Loader.StartGame()`), skipping only the two window blocks - the SDL3 window and its icon
  (`DesktopMain.cs:221-239`). **It does not call `e.Execute()`** (finding 4b): like TestRunner it calls
  `ExecuteLogicalThreadOnly()` and `CallOnPlatformAvailable()`, then blocks on
  `TestDriverModule.Completed` with `JOYCE_TEST_TIMEOUT` and exits with the script's exit code.
  Headless without a script is refused (nothing would end it).
- **A real headless flag, `Engine.IsHeadless`**, read by the `Engine` constructor from the
  GlobalSetting `joyce.Headless`, which `DesktopMain` sets from `--headless` or `JOYCE_HEADLESS`
  after the settings overrides (`DesktopMain.cs:204`) and before the engine is created - one
  source for both switches. `SetupDone` does not need it; the gate is per frame. It gates
  `_platform.CollectRenderData` (`Engine.cs:737-744`): no mesh, animation, texture or renderbuffer
  is created on the GPU side. Entities, transforms, physics, baked models and behaviours are all
  there; only drawing is not. This is the one GL seam on the logical thread (review: no `IThreeD`
  caller outside `Splash/`; `UploadImmediately` is honoured only in `CameraOutput`).
  `Engine.SetHeadless()` is **not** used: it would switch off the logical-thread asserts the
  threading rules depend on.
- **The unguarded backend calls** - `_setMouseEnabled`, `_setKeyboardEnabled`,
  `_getActualViewRectangle` - get null guards (headless, the view rectangle is the 320×200
  `view.size` that `SetupDone` already sets, `Platform.cs:725`), as `SetFullscreen` has.
- **No sound.** `Boom.NullSoundAPI` hands out a `NullSound` - never null: every property settable,
  `Play`/`Stop` do nothing - and `LoadSound` returns a completed task, so `Jukebox` and
  `ClusterMusicModule` work unchanged. Registered as `ISoundAPI` in headless mode.
- **Faster sequence.** A GlobalSetting `debug.option.fastStart` shortens the timeline offsets to
  **200 ms to the root scene and 400 ms to kickoff** - distinct, because the timeline keys its
  actions by target time and two at the same instant overwrite each other (`Timeline.cs:13, 150`).
  Not to 0: kickoff waits for the world by re-scheduling itself (`root/Scene.cs:172-176`,
  `Timeline.cs:60-77`) with no delay and a Warning per retry.
- Gate: the existing `startup-smoke.json`, `world-gen-smoke.json` and the narration save/restore
  pair pass headless.

### 2.2 Test verbs (H-b)

A game-side `nogame.testing.TestVerbsModule`, in `nogame.Main`'s module list next to
`TestDriverModule` (`Main.cs:32-36`) - not a dependency of it: `TestDriverModule` is engine code and
cannot reference `nogame` - and **active only while a test script runs**: it activates when
`TestDriverModule` resolves a script path (exposed for this) and is inert otherwise. Added to
`nogameCode.projitems` by hand. It answers injected events -
`inject` already carries a type and a code, so ExpectEngine stays unchanged:

| Event (`inject`) | Code | Does |
|---|---|---|
| `test.player.teleport` | `x,y,z` | puts the walking player (or the ship) there |
| `test.player.mode` | `walk` / `drive` | switches like `<change>`, waiting for the switch to finish; reports `test.player.inMode` (**as built, KAR-531**: it also waits until the player is settled - 3 s after kickoff the ship is still being set up and `MainPlayModule` rejects a switch) |
| `test.tale.talkTo` | `offer:<type>` / `role:<role>` / `npc:<id>` | finds a materialised TALE NPC that matches (an NPC with that offer now, by `FindPlayerOffer`) **and has an active `TaleConversationBehavior`** - only an outdoor NPC in its stay part has one (`TaleEntityStrategy.cs:533-540`) - while `Narration.MayConverse()` holds; puts the player beside it and **calls that behaviour's action directly** on the logical thread (a new `internal TriggerAction()` that hands the protected `OnAction` a real event, `new Event(ActionEvent, null)`, as the `Clickable` factory does - `OnAction` marks it handled first, `TaleConversationBehavior.cs:166`), the way `<interact>` ends up doing. Not by pushing its `ActionEvent`: that type is the same for every TALE NPC (`"TaleConversation.action"`, `ANearbyBehavior.cs:39-42`, `TaleConversationBehavior.cs:37`) and its subscription has no distance selector (`ANearbyBehavior.cs:250`), so one push would start a conversation with every NPC in range. When none qualifies it reports `test.tale.talkTo.failed` at once, so a script fails fast instead of timing out |
| `test.quest.arrive` | — | puts the player at the followed quest's current target (**as built**: the goal's trigger entity carries a `QuestGoal` component naming its quest) |
| `test.tale.need` | `<request type>` | **added in KAR-531**: the nearest NPC ready to talk that could ask it gets the need (its need properties set inside their bounds), checked with `FindPlayerOffer`; reports `test.tale.needs` with the npc id. Measured: a new game's NPCs have no needs (hunger 0.002–0.08 around the start against `food_delivery`'s 0.35; 0 of 71 ready NPCs offered anything), so without it no script meets an offer. Refuses needs a test cannot make up honestly: trust-gated, in transit, desperation |

**As built (KAR-531):** a verb that cannot be done pushes `test.fail` with the reason, and
`TestDriverModule` fails the script at once (the first result counts) - a `talkTo` that finds no
NPC lists the ready ones with their roles and offers. The verbs act in their event handler, which
runs on the logical thread in the frame's event pass - not through `QueueMainThreadAction`,
which held 500–700 actions while a cluster generated and made a `test.quest.arrive` miss its
20 s. And no verb event lies below another (`TestVerbsTests`): `SubscriptionManager` delivers an
event to the subscribers of every prefix of its path, so a reply `test.player.mode.done` reached
the `test.player.mode` handler and looped forever inside one event pass.

And it reports what scripts need to see, as events (`expect` can match them):

| Event (reported) | Code |
|---|---|
| `test.tale.talking` | npc id, when a conversation started |
| `quest.request.phase` | `pickup` / `deliver`, as the request quest enters a phase |
| `tale.npc.held` / `tale.npc.released` | npc id |
| `quest.request.passenger` | `created` / `handedOver` |

Choosing a dialogue option needs no verb: scripts inject `input.key.pressed` with the digit, as
`narration-save.json` already does (`<interact>` would be eaten by the select gate,
`Narration.cs:313-328`).

The reported events are plain `Event(type, code)` pushes, which `JoyceTestEventSource` sees at
the root (`JoyceTestEventSource.cs:22, 27`). They are pushed by game code - the request quest, and
for hold and release a subscriber in `RequestQuestModule` (**as built**: to new
`TaleManager.NpcHeld` / `NpcReleased` events, since `OnHold` belongs to the spawn operator), not
`TaleManager` itself, which also runs in xUnit and TestRunner without an event queue. Cheap
enough to stay on in the shipped game.

Scripts must expect events in the order the game emits them: ExpectEngine drops what does not
match while it waits. Accepting an offer starts `offer_food_yes` *before* its text, so
`quest.request.phase pickup` comes before that node's `narration.node.reached`.

### 2.3 First scripts and CI (H-c)

Under `models/tests/game/`:

1. `request-food-delivery.json`: `talkTo offer:food_delivery` → choose accept → `quest.triggered`
   → `quest.request.phase pickup` → `quest.arrive` → `deliver` → `quest.arrive` →
   `quest.deactivated` (success).
2. `request-lift-passenger.json`: `talkTo offer:lift_home` → accept → conversation ends →
   `tale.npc.held` → `quest.request.passenger created` → `player.mode drive` → `quest.arrive` →
   `quest.request.passenger handedOver` → `tale.npc.released`.
3. `request-lift-save-load.json` + `...-verify.json`: as 2 up to `created`, `TriggerSave`, quit;
   second process on the same `--rwpath` → `tale.npc.held` → `quest.request.passenger created`
   (recreated beside the player). The ride's state is not saved, only the phase, so the second
   process holds the NPC **again**; the script expects that.

**As built (KAR-533, 2026-12-05):** script 1 runs in CI. Scripts 2-3 do not yet: the lift
passes when the nearest walking NPC is east of the start and fails when it is north of it, where a
populated neighbouring cluster loads - the conversation freezes for over a minute (KAR-536) and
the game can die in spawn code (KAR-535); a third crash found on the way, a hull assertion, is
fixed (KAR-534). Both bugs are fixed first, then 2-3 join the CI set. The mutation check uses the
delivery instead of the handover: without its completion the job fails.

**As built, part 2 (2026-12-05):** KAR-535 (heat map covered half the world) and KAR-536 (a
stopped kinematic body kept its velocity - the real cause of the frozen conversation) are fixed;
script 3 found KAR-537 (creator ids depended on registration order: a save made during a quest
crashed on load). Scripts 2-3 now run in CI; the handover mutation (no release) fails the lift
script.

A CI job `game-scripts` (parallel to `build-test`, after the bake and `dotnet build
Karawan/Karawan.csproj`) runs them headless with `tests/run-game-script.sh`, a per-script timeout
(budget: 3 min each; world generation alone may take tens of seconds), and uploads the log on
failure. Headless needs no natives: no SDL3 window is built, OpenAL loads lazily, Karawan does not
reference JoyceFbx.

## 3. Work packages

| WP | Content | Depends on |
|---|---|---|
| **H-a** | `--headless` (no `Execute()`; logical thread only, waits for the script), `Engine.IsHeadless` gating render data, guarded backend calls, `NullSoundAPI` + `NullSound`, `fastStart` (200 ms / 400 ms); the existing game smoke scripts pass headless; runtime measured. | — |
| **H-b** | `TestVerbsModule` (test-only, in `nogame.Main`, gated on a script) and the reported events (hold/release via `RequestQuestModule`). | a |
| **H-c** | The three scripts, the CI job, a mutation check (a deliberately broken handover fails CI). | a, b |
| **H-d** | Docs: EXPECT_IMPLEMENTATION (headless game scripts, verbs, events), TESTING_STRATEGY, CLAUDE.md's test section; the S3 and lift plans' "owner's in-game check" notes. | c |

## 4. Decisions (owner)

**Decided (owner, 2026-12-04): D1–D4 as recommended.**

- **D1 — Headless game mode, not a virtual display.** Recommended. The alternative - the real
  game under xvfb with Mesa's software GL in CI - also tests rendering, but the game has never run
  on Linux (PLATFORM-BACKEND-STATUS: GATE-C never run), CI has no GPU emulation, and rendering is
  not what these flows test.
- **D2 — The real launcher with `--headless`, not a "game mode" in TestRunner.** Recommended: one
  boot path, so the test boots what ships. TestRunner stays the DES harness.
- **D3 — Player verbs as injected test events handled by a test-only game module, not new
  ScriptRunner step kinds.** Recommended: ExpectEngine stays host-agnostic (its design rule), the
  script format does not change, and the verbs live next to the code they drive.
- **D4 — CI runs the game scripts on every push and PR, as a parallel job.** Recommended if H-a
  measures the whole set under about five minutes; otherwise on PRs only. The review estimates
  5-10 minutes for three scripts and the two-process pair.

## 5. Verification

- H-a: `startup-smoke`, `world-gen-smoke` and the narration save/restore pair pass with
  `--headless`; the same scripts still pass with a display; no GL call is made headless (a guard
  that throws in `GlThreeD._getGL` when headless, checked by running them).
- H-b: xUnit for the verbs' pure parts (parsing the codes, choosing the NPC for `offer:`), and the
  reported events pinned where they are pushed.
- H-c: the three scripts pass in CI; breaking the handover (or the hold) on purpose makes CI fail.

## 6. Risks

- **Hidden GL or backend dependencies** beyond render data: the review found the three unguarded
  backend calls (§2.1) and no other GL path on the logical thread; anything H-a still finds by
  running gets the same headless guard.
- **Kickoff retries:** 400 ms makes the no-delay re-scheduling of a kickoff that finds no world
  unlikely, not impossible. If H-a sees "Rescheduling action" repeated, the fix is a delay in
  `Timeline._reschedule`, not a longer offset.
- **Found on the way, not in scope:** a `TaleConversationBehavior`'s `Clickable` factory
  (`ANearbyBehavior.cs:240`) fans out the same way as its `ActionEvent`; worth its own ticket.
- **Determinism:** world generation and TALE are seeded, but the logical thread's timing is not;
  scripts wait for events, never for times, and `talkTo offer:` picks whichever NPC qualifies.
- **Runtime:** world generation for the start cluster may take tens of seconds; H-a measures it
  and D4 follows.
- **Scope creep into a general test DSL:** the verbs stay the handful these flows need; more come
  with the flows that need them.

## 7. Not in this plan

Rendering correctness tests (screenshots), Android, the TALE TestRunner suite in CI (its own
question), a load-during-play command (two processes are enough).

## 8. Review record

**Round 3 (Fable, 2026-12-04): GREEN.** All round-2 findings resolved and correct against the
code. Two notes worked in: `TriggerAction` hands `OnAction` a real event (§2.2); §3's stale
offset (§3).

**Round 2 (Fable, 2026-12-04): YELLOW, close to GREEN.** All 12 round-1 findings resolved and
correct against the code. New, worked in:
1. Pushing a behaviour's `ActionEvent` reaches every TALE NPC in range → the verb calls the chosen
   behaviour's action directly (§2.2).
2. No hook to set the flag "before SetupDone" → `joyce.Headless` read by the `Engine` constructor,
   set by `DesktopMain` from both switches (§2.1).
3. The window-icon block must be skipped too (§2.1).
4. Equal offsets collide in the timeline → 200 ms and 400 ms (§2.1).
5. The retry spin is only made unlikely → §6.
6. Cosmetic (§8 references).

**Round 1 (Fable, 2026-12-04): YELLOW.** §1 confirmed (with additions). 12 findings, worked in:
1. `Execute()` dereferences the missing backend and no frame runs without `_platformIsAvailable`
   → logical thread only, wait for the script, exit with its code (§1.4b, §2.1).
2. `SetHeadless()` only disables the threading asserts → a real `Engine.IsHeadless` (§2.1).
3. Three unguarded backend calls → null guards in H-a (described §1.4b, fixed §2.1).
4. `FindSound` callers dereference the result → `NullSound`, a completed `LoadSound` (§1.4, §2.1).
5. `TestDriverModule` cannot depend on game code → `TestVerbsModule` in `nogame.Main`, gated on
   the script path; projitems (§2.2).
6. Choosing an option already works by injecting the digit → verb dropped (§1.7, §2.2).
7. `talkTo` needs an NPC with an active conversation behaviour and `MayConverse` → filter, fail
   fast (§2.2).
8. Reported events fit the contract; push hold/release from `RequestQuestModule`, not
   `TaleManager` (§2.2).
9. Offsets to 0 make kickoff spin with Warnings → about 200 ms (§2.1).
10. The ride state is not saved → the restored quest holds again; the script expects it (§2.3).
11. CI: build Karawan after the bake; no natives needed; 3 min per script (§2.3, D4).
12. No contradiction with CLAUDE.md or recorded decisions.
