# The lift passenger follows the player (plan)

> KAR-513 (c). Builds on TALE S3's lift requests (`lift_home`, the trust-gated `help_request`;
> done, [TALE-S3-NPCS-ASK.md](../done/TALE-S3-NPCS-ASK.md)).
> **Status:** draft; **review GREEN** (Fable, round 3, 2026-12-01; rounds 1–2 YELLOW, all findings worked in, §9); owner decisions taken 2026-12-01 (D1 with the handover, D3; §5) · **Written:** 2026-12-01 · Line references are from
> `origin/master` at `e8b86d61`.

Today a lift is a quest without a passenger: the player accepts, drives to the requester's home
(or hangout, or a bar), and the quest succeeds. The NPC stays where it was and walks its own
schedule. The owner wants the passenger to **come along**: it follows the player on foot, rides
invisibly in the hover car, reappears when the player gets out, and gets out at the destination.

## 1. What the code does today

1. **A TALE NPC cannot follow a moving target.** It moves only along a route built once
   (`SegmentNavigator.SegmentRoute` is `required`/init-only, `SegmentNavigator.cs:44-56`) to
   `schedule.CurrentLocationId` (`TaleEntityStrategy.cs:397-404, :432`). No "follow an entity"
   behaviour exists for NPCs; `ToSomewhere.ParentEntity` / `EntityWaypoint` follow an entity but
   move only a marker (`ToSomewhere.cs:383-389`).
2. **The schedule pulls the NPC back.** A materialised NPC advances through its strategy: a
   `StayAt` timeout or an interrupt calls `AdvanceNpc` and routes it to the next location
   (`TaleEntityStrategy.cs:109-118, :146-187`); `AdvanceNpc` overwrites location, transit and
   `CurrentWorldPosition` (`TaleManager.cs:1440-1462`). An NPC forced elsewhere is fought by
   its own schedule. Precedent for freezing it: `EnterTier2Mode` (`:194-200`).
3. **An NPC dies with its spawn fragment, wherever it stands.** `EntityCreator` sets
   `Owner(fragmentId)` (`EntityCreator.cs:136-146`); `PurgeFragment` despawns by owner
   (`TaleSpawnOperator.cs:296-319`); `WiperSystem` kills owned entities outside the loaded area
   (`WiperSystem.cs:8-50`). A passenger taken across town would vanish.
4. **A dematerialised NPC keeps living.** The Tier-3 background tick advances every schedule
   that is not materialised (`TaleManager.cs:1805-1809`), and the spawn operator materialises it
   wherever `PositionAt` says when its fragment loads (`TaleSpawnOperator.cs:322-545`).
   `DepopulateCluster` keeps it because accepting marks player contact
   (`PlayerRequests.cs:283`, `TaleManager.cs:453-515, :1027-1031`).
5. **One player entity at a time.** Switching between walking and driving deletes one entity
   and creates the other at `GameState.PlayerPosition` (`WalkModule.cs:75-80, :104`,
   `HoverModule.cs:153-158, :202-215`); `engine.Player` is an `EntityObserver` with
   `AddOnChange` (`Engine.cs:136`, `EntityObserver.cs:104-133`). The car is not parked: it
   appears where the walker stood.
6. **Collisions.** An NPC body is kinematic, non-tangible, detectable and sensitive to
   `PlayerVehicle` (`CharacterModelDescriptionFactory.cs:49-70`); a vehicle contact becomes a
   `CrashEvent` and the NPC collapses (`CitizenCollisionRouter.cs:65-69`,
   `TaleEntityStrategy.cs:76-82`). `SetVisible` only flips render flags
   (`TransformApi.cs:157-185`); a hidden body still collides. There is no API to strip a body
   from a live entity (`EntityCreator.cs:224-247` builds it once).
6b. **No NPC is dematerialised one at a time.** `TaleEntityOwnership` has only
   `Record/TryGet/RemoveOwnedBy/RemoveDeadOwnedBy` (`TaleEntityOwnership.cs:40-98`); the spawn
   operator dematerialises by fragment only. `SpawnCharacter` marks the schedule materialised
   (`TaleSpawnOperator.cs:348`) frames before the entity exists (its creation closure,
   `:465-479`).
6c. **The player entity goes through `default` on every switch** (`WalkModule.cs:77`,
   `HoverModule.cs:155`); the new one is set after an async model load.
7. **The quest never touches the NPC.** `RequestQuestStrategy` is pickup → deliver, both
   `GoToStrategy` to fixed positions (`RequestQuestStrategy.cs:61-81`); for a lift the pickup is
   the NPC's position at offer time (`PlayerRequests.cs:125-129`). `CompletePlayerRequest` and
   `FailPlayerRequest` apply trust and properties, but neither moves the NPC (`:344-400`).
8. **Save.** `RequestQuestData` is persistable with requester id, positions, deadline, `Phase`
   (`RequestQuestData.cs:13-29`); the quest is rebuilt from it (`RequestQuestCreator.cs:19-37`).
   A schedule is saved only with a player deviation (`TaleModule.cs:228-242`); entities and
   strategy state are never saved.
9. **The taxi's passenger is a stand-in.** The person waiting at the destination is a non-TALE,
   physics-less dummy deleted on exit (`DrivingStrategy.cs:41-100, :151-155`); it is created
   by an `async void` with a catch, and it has an Owner (it passes `Fragment`).
10. **Load order.** `AutoSave` restores quest entities (`EntitySaver.LoadAll`, `AutoSave.cs:599`,
   creator actions queued to the main thread, `EntitySaver.cs:302-311`) **before** TALE
   registers the saved schedules (`:606` → `TaleModule._onAfterLoadGame` → `RegisterNpc`).
11. **Accepting happens inside the conversation.** `tale.request.accept` fires from the
   narration script while `TaleConversationBehavior` still owns the NPC and the dialogue
   (`TaleModule.cs:430-451`).

## 2. Approach

**For the ride, the TALE NPC hands its body to a stand-in.** At pickup, the TALE NPC is
**held**: dematerialised, and its schedule frozen. A **passenger entity**, built like the taxi's
dummy but with the NPC's own character model, takes its place and follows the player. At the
destination the stand-in is removed, the held NPC is **released** at the destination, and TALE
materialises it there as usual. This sidesteps findings 1–3: the stand-in has no route, no
schedule and no owner fragment. Finding 4 becomes "held NPCs are skipped". The alternative,
teaching the TALE strategy a follow mode (§5 D1), touches the strategy stack and the ownership
and wiper rules, all for one quest.

### 2.1 Held NPCs (engine)

`TaleManager.HoldForPlayer(npcId)` / `ReleaseFromPlayer(npcId, locationId, fallbackPosition, gameNow)`:

- **Hold.** Adds the id to a **held set that does not need the schedule to exist** (finding
  10: the quest may restore before TALE registers the schedule; `RegisterNpc` keeps a
  registered NPC held if its id is in the set or its JSON says `held_by_player`, §2.5). Freezes
  the schedule: no storylet ends while held. The entity is removed by a new
  `TaleSpawnOperator.DematerializeNpc(npcId)` (finding 6b), on the logical thread: it takes
  the ownership record out, disposes the entity, and reports its position to
  `OnNpcDematerialized` as `PurgeFragment` does. `TaleManager` (JoyceCode) cannot call into the
  spawn operator (nogame), so it gets an `OnHold` callback that the spawn operator sets, like
  `OnInterruptSet` (`TaleSpawnOperator.cs:56`). The creation closure checks the held set
  beside its vanished-fragment check (`TaleSpawnOperator.cs:465-479`), so an entity still in
  flight when its NPC is held is dropped.
- **While held:**
  - the spawn operator never materialises the NPC;
  - the background tick skips it;
  - `DepopulateCluster` keeps it, as it already does for known NPCs;
  - `GetNpcsInFragment`, `GetNpcsInCluster` and `GetNpcIdsInCluster` leave it out, which covers
    the background tick and the live encounter tick (`TaleModule.cs:796`,
    `RuntimeSocialEvolver.cs:128`) in one place: it neither advances, meets nor gossips;
  - an NPC request claim may still pick it (`TaleSocialRules.cs:192`) and set an interrupt; with
    no entity and no tick it waits and fires after release. Accepted: rare, and harmless.
- **Release.** Places the schedule at `locationId`: `CurrentLocationId`, not in transit, and
  `CurrentWorldPosition` at the location's entry. If the cluster's spatial model is gone (it
  was depopulated while the player drove, `TaleManager.cs:517`), the position is
  `fallbackPosition` (the quest's saved destination). It starts a fresh stay there, as on any
  arrival, and clears the hold.
- **Release without a location** (the fail path, §2.3): `CurrentLocationId = −1`,
  `CurrentWorldPosition` = the drop point, and `CurrentEnd = gameNow`, so the next spawn or
  tick advances it. It stays at the drop point until its first storylet with a place of its
  own (home, work, a street): a "current" storylet resolves to −1 again
  (`TaleManager.cs:1897-1908`), with its Warning expected in this state.
  `NpcSchedule.PositionAt` today falls back to `HomePosition` with an Error when the location is
  missing; for `CurrentLocationId < 0` it returns `CurrentWorldPosition` instead (or
  `HomePosition` while that is still zero, as `GetNpcsInFragment` does, `TaleManager.cs:1166`),
  so the NPC appears where it got out, not at home. No schedule has a negative location today
  (every creation path sets one ≥ 0), so the branch changes nothing else. Nothing is materialised directly: the spawn operator's next pass
  finds the NPC in its loaded fragment, as for any NPC; otherwise it stays Tier 3.

All of this lives in `JoyceCode/engine/tale`. It is pure and testable without ECS, and it does
not touch the shared rules or the bake.

### 2.2 The passenger (game)

`nogame.quests.Request.Passenger`:

- **The entity.** Built with the requester's character model through the same model choice the
  spawn operator uses (per occupation, from the NPC's seed), like the taxi's dummy (finding 9)
  but with `Fragment = null` (no Owner, so neither a fragment purge nor the wiper removes it)
  and **no body at all**: nothing in the ride needs one, and without one nothing can run it
  over (finding 6). Physics name `nogame.quests.request.passenger`, distinct from the taxi's.
  The creation is asynchronous (the model loads) and keeps the taxi's catch around the
  `async void`; the entity is touched only on the logical thread after the await.
- **The movement.** Each frame it aims at a point about 1.5 m behind and 1 m beside the player.
  It walks, or runs when that point is more than 4 m away, at the player's walking and running
  speeds, and stops within 0.5 m. It stands on the player's height: the player walks the
  pavement collider, which since KAR-512 is the drawn pavement. It moves its transform
  directly. Its animation is set with `SetAnimation` (walk, run, idle) from the behaviour,
  like `AnimationOnlyBehavior` — not `IdleBehavior`, which needs a body
  (`CharacterAnimationDriverTests.cs:375-387`).
- **No path-finding.** It walks straight at its target. If it is ever more than 25 m from the
  player for more than 3 s (a wall, a fall, the player sprinting away), it steps back in 2 m
  behind the player (§5 D3).
- **When the player gets into the car** (`engine.Player` changes to the ship, finding 5; the
  hook ignores the `default` in between, finding 6c, and uses `AddNowOnChange` for the first
  attach): the passenger is hidden (`SetVisible(false)`) and rides at the ship's position.
- **When the player gets out:** it reappears 1.5 m beside the walker.
- **Removal.** It is removed when the quest ends, and when the request quest module shuts down.

### 2.3 The quest

For lifts, `RequestQuestStrategy` gets a **riding** phase:

1. **Pickup.** The quest starts at the NPC, which is where the player accepts the request. The
   NPC is still in the conversation then (finding 11), so the quest waits for the conversation
   to end. `Narration` has no such state; the riding phase polls, in its existing
   `_onLogicalFrame` (`RequestQuestStrategy.cs:109-119`), until
   `TaleNarrationBindings.Session?.NpcId` is no longer the requester (`TaleModule._onScriptEnded`
   clears the session, `TaleNarrationBindings.cs:375`; subscribing to `ScriptEndedEvent` as well
   would race that handler). On that frame it holds the NPC and creates the passenger wherever
   the NPC's entity stands at that moment, walking or not: the stay timer is not paused by a
   conversation (`StayAtStrategyPart.cs:83-89`). Phase 1, "riding". The passenger appears as the
   dialogue closes. If the NPC is not materialised at that moment (a re-load), the passenger is
   created beside the player instead. `RequestQuestData`'s constructor picks the start phase by
   type: "pickup" for food, "riding" for lifts (today it maps phase 0 to "pickup" for every
   type, `RequestQuestData.cs:30, :112`).
2. **Deliver.** This is the existing `GoToStrategy` to the destination. Arriving there in either
   mode, with the passenger in tow (§5 D4), completes the quest:
   - the passenger says its thanks line as a toast ("That's me. Thanks for the lift.");
   - the stand-in is removed;
   - `ReleaseFromPlayer(requester, destination)` places the NPC;
   - `CompletePlayerRequest` applies the trust gain as today.
**The handover** (owner, 2026-12-01: "the actual NPC would need to be there departing"). Whenever
the ride ends, at the destination or not, the real NPC takes over in place: `ReleaseFromPlayer`
first, so its schedule stands where the passenger is; the stand-in stays until the spawn operator
reports the real entity for that id (materialised in a loaded fragment), at most 2 s, and is then
removed. Released at the destination, the real NPC is placed at the location's entry, so the
stand-in walks there before the handover, or the handover happens at the entry if the stand-in
is hidden in the car.

3. **Fail or give up** (deadline, or the quest log's give-up): the passenger "gets out where it
   is" (§5 D5), with a toast ("I'll walk from here."). The stand-in is removed, and
   `ReleaseFromPlayer` releases the NPC without a location, at the player's position (§2.1,
   "Release without a location"). It then walks its own schedule from there. (A "nearest street
   location" lookup by position does not exist; `SpatialModel` only searches from a location id,
   `SpatialModel.cs:127`.)
   `FailPlayerRequest` applies as today.

The pickup phase disappears for lifts, because pickup and accept happen in the same place. Food
deliveries are unchanged.

### 2.4 How many passengers

**One.** This follows from one request quest at a time (S3 D4). The taxi is a separate quest
whose passenger is abstract, so a taxi fare and a lift can run at once; the lift passenger then
simply rides along. §5 D2.

### 2.5 Save and load

- **`RequestQuestData`.** `Phase` 1 now means "riding" for lifts. On load the quest rebuilds
  itself (finding 8): it re-holds the requester and recreates the passenger beside the player.
- **The schedule.** The held NPC has a player deviation, so its schedule is saved. The schedule
  JSON gains `held_by_player: true`, so that on load the spawn operator does not materialise it
  before the quest has been restored. The quest re-holds it anyway, so the flag only covers that
  window. An old save without the flag loads unchanged.
- **Consistency on load.** The quest restores before TALE registers schedules (finding 10);
  its hold only puts the id in the held set, and `RegisterNpc` honours it. If a quest restores
  and its requester is not held (an inconsistent save), it holds it.
- **Orphans are released lazily.** On load, TALE registers schedules on a pool-thread
  continuation while the quest is restored on the logical thread, so "held, but no quest" is
  briefly true for a legitimate hold. No first-frame check, therefore: when the spawn operator
  would materialise a held NPC, it asks whether a running request quest holds it; if none has
  for 10 s of real time since the hold was first seen, it releases the NPC where it is. Nothing
  stays held forever, and no legitimate hold is released during a load.

## 3. Work packages

| WP | Content | Depends on |
|---|---|---|
| **L-a** | Engine: hold (an id set) and release with its fallback position; the skips in the spawn operator (including its creation closure), background tick, encounter tick, `GetNpcsInFragment` and depopulate; `RegisterNpc` honouring the set and the JSON flag; `TaleSpawnOperator.DematerializeNpc`. `held_by_player` in the schedule JSON. xUnit. | — |
| **L-b** | The passenger entity, `FollowPlayerBehavior` (follow, run, step back in), and hiding and restoring around the mode switch. | — |
| **L-c** | The quest: the riding phase, completion and release at the destination, fail and give-up release, save and load with both consistency repairs, toasts. | a, b |
| **L-d** | Acceptance (§6), docs (QUEST_SYSTEM, the S3 plan's lift notes, TALE ARCHITECTURE on held NPCs), status fragment. | c |

L-a and L-b can be done in parallel. New files go into the `.projitems` files by hand.

## 4. Cost

At most one passenger exists. Its behaviour does a vector step and an animation choice per
frame. Holding and releasing are O(1) dictionary operations. The skips add one set lookup each
to the spawn operator's pass and to the background tick.

## 5. Decisions (owner)

- **D1: a stand-in for the ride, not the TALE NPC itself.** **Decided (owner, 2026-12-01), with
  the handover:** the owner asked whether the real NPC must not be there when the passenger gets
  out mid-ride. It is: released where the passenger stands, and the handover (§2.3) keeps the
  stand-in until the real entity exists, so nobody vanishes. Recommended (§2). The alternative,
  a follow mode in `TaleEntityStrategy` (re-owning the entity, exempting it from the wiper,
  freezing the schedule inside the strategy), is more invasive and buys nothing visible: the
  player sees the same model either way.
- **D2: one passenger.** Recommended. It follows from one request quest at a time.
- **D3: a lost passenger steps back in** (**decided, owner, 2026-12-01**) 2 m behind the player, after 3 s at more than 25 m.
  Recommended over failing the quest ("you lost your passenger"). Without path-finding, a
  passenger can get stuck on a building corner, and that should not cost the player the request.
- **D4: arriving counts in either mode.** Recommended. Arriving on foot or by car, within the
  usual 10 m of the destination, completes the lift, because the passenger is always with you.
- **D5: a failed or abandoned lift drops the passenger near the player.** Recommended. The NPC
  stays where it got out and walks on from there. The alternative, putting it
  back where it was picked up, would be a teleport the player might witness.
- **D6: no seat.** The passenger is invisible in the hover car; there are no visible passengers
  in the ship model. Recommended for now; a visible passenger would need a seat in the model
  and its own animation.

## 6. Verification

- **L-a xUnit.**
  - A held NPC is never in `GetNpcsInFragment`; the background tick does not advance it; it
    survives depopulation.
  - Release places it at the location's entry, not in transit; without a spatial model, at the
    fallback position.
  - Hold before register, then register: still held, not advanced (the load order).
  - Release without a location: the spawn position is the drop point, not home (and home while
    no position was ever written); a "current" storylet keeps it there; its first storylet with
    a place moves it on.
  - An orphaned hold is released only after the grace, never while a quest restores.
  - Holding while its entity is being created drops the entity.
  - A held NPC takes part in no live encounter.
  - The flag round-trips through the schedule JSON, and an old save loads.
  - A held NPC with no quest is released.
- **L-b.** xUnit for `FollowPlayerBehavior`'s pure part: the target point, walk and run
  thresholds, stopping distance, and the step-back rule after 3 s at 25 m. The animation call
  is pinned by `CharacterAnimationDriverTests`' source scan, which the new creation site must
  pass.
- **L-c.** xUnit for the quest's phase transitions and the release calls, through a seam like
  `RequestQuestRules`, including the start phase by type. A TestRunner script: accept a lift →
  the conversation ends → the requester's entity is gone and a passenger exists → complete →
  the NPC's schedule is at its home, not held. The requester's stay is short, so it may already
  be walking when the conversation ends.
- **Under automated test since KAR-533 (2026-12-05):** `models/tests/game/request-lift-passenger.json`
  (accept → held → stand-in → drive → arrive → success → released → handed over) and the pair
  `request-lift-save.json` + `request-lift-load-verify.json` (save during the ride, load in a second
  process, the ride ends normally) run headless in CI. What they cannot see is the look - the
  follow, the get-in and get-out, the person at their door - so the check below stays.
- **The owner's in-game check:**
  - accept a lift, and the person walks behind you;
  - get into the car, and they are gone;
  - get out, and they are beside you;
  - drive to their home, and they say thanks and appear at their door;
  - save during the ride and load: they are beside you again.
- **Gates:** xUnit (CI filter) and the TALE suite. The bake is untouched (no shared rules
  change).

## 7. Risks

- **Straight-line following** looks odd around corners and through crowds. The step-back rule
  covers getting stuck. Proper path-finding to a moving target would be its own work.
- **A held NPC is the only NPC that stops living** while the player has it. The two repairs
  in §2.5 and the deadline bound how long that lasts.
- **The release spawn.** The real NPC appears on the spawn operator's next pass; the handover
  (§2.3) keeps the stand-in until then, at most 2 s. L-c checks how it looks.

## 8. Not in this plan

A visible passenger in the car (D6); several passengers; passengers for food deliveries; NPCs
joining the player unasked (S5); a passenger reacting to how the player drives (a later S1
world action: "drive" already counts for taxi fares).

## 9. Review record

**Round 3 (Fable, 2026-12-01): GREEN.** All 7 round-2 findings confirmed; the `PositionAt`
branch changes no existing schedule (none is negative today). Four small corrections worked in:
the −1 state lasts until the first storylet with a place (§2.1, test); always release at the
drop point, since no position lookup exists (§2.3, D5); the zero-position guard (§2.1); the
stale citation removed (§2.3).

**Round 2 (Fable, 2026-12-01): YELLOW.** All 9 round-1 findings confirmed. 7 new, all worked in:
1. Release to −1 would spawn the NPC at home (`PositionAt` falls back to `HomePosition`). →
   `PositionAt` uses `CurrentWorldPosition` for −1, and the stay ends at once (§2.1, test).
2. The first-frame orphan check races the load. → Lazy release after a 10 s grace (§2.5, test).
3. `Narration` has no conversation-end state. → Poll `TaleNarrationBindings.Session` (§2.3).
4. The NPC may already be walking when the conversation ends. → Said so; the script exercises
   it (§2.3, §6).
5. `TaleManager` cannot call the spawn operator. → An `OnHold` callback (§2.1).
6. §7 contradicted §2.1. → Struck.
7. Filter held ids where the cluster lists are handed out. → §2.1.

**Round 1 (Fable, 2026-12-01): YELLOW.** §1 confirmed against the code. 9 findings, all
worked in:
1. No per-NPC dematerialise; a race with in-flight creation → `DematerializeNpc` and the
   check in the creation closure (finding 6b, §2.1, tests).
2. The quest restores before TALE registers schedules → the hold is an id set; `RegisterNpc`
   honours it (finding 10, §2.1, §2.5, test).
3. Accepting happens inside the conversation → the hold waits for the conversation to end
   (finding 11, §2.3).
4. A body cannot be removed and is not needed → no body; animation from the behaviour, not
   `IdleBehavior` (§2.2).
5. `engine.Player` passes through `default` → the hook ignores it (finding 6c, §2.2).
6. Paths the hold missed: live encounters (skip), NPC claims (fire after release, accepted), a
   depopulated cluster without a spatial model (fallback positions) → §2.1, §2.3.
7. The start phase by type → §2.3.
8. Keep the taxi's catch around `async void`; release lets the next spawn pass materialise →
   §2.1, §2.2.
9. Tests for 1, 2 and the missing spatial model → §6.
D2 note: the physics name is distinct from the taxi's (§2.2).
