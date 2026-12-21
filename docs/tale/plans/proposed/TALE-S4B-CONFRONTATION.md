# TALE S4b — NPCs confront the player (stage plan)

> Stage S4b of [TALE-EMERGENT-STORIES.md](TALE-EMERGENT-STORIES.md) (KAR-540). Depends on S1
> (the player in the social graph: trust, `player_fact.*`, world actions; done), S2 (hearsay;
> done) and S4 (groups with aims; done). Owner, 2026-12-06: S4b before S5.
> **Status:** draft; **review GREEN** (Fable, round 5, 2026-12-06; rounds 1-4 YELLOW, all findings
> worked in, §10); owner decisions D1-D6 taken 2026-12-06 as recommended (§5) · **Written:** 2026-12-06 · Line references are from
> `origin/master` at `306f9567`.

The owner wants NPCs able to engage the player physically (roadmap §8 Q2): today an NPC the
player hits runs away, and no NPC ever hits back or starts a fight. S4b lets an NPC whose TALE
state says so - a grudge, a group at odds with the player - walk up to the player and fight, and
lets the outcome change TALE state. It is **triggered by TALE state, never scripted** (roadmap
S4b), and it is a gameplay system of its own: approach, strike, animation, damage, what happens
when the player loses or wins.

## 1. What exists (survey)

**The player's side.**
- The walking player punches on `<fire>` (mouse button 0, the touch fire button):
  `WalkController.cs:420-452` plays `Punch_RightHand` and arms the right-hand collider for about
  23 frames (`_setHandArmed`, `:133-141`, `:333-341`). The hand is a kinematic sphere (r 0.1)
  that follows the bone `MiddleFinger2_R` (`EntityCreator.cs:296-350`); armed, its solid layer is
  `PlayerMelee`.
- Health: `GameState.Health` (`GameState.cs:22`, starts at 1000) is lowered only by vehicle
  contacts in `DriveCarCollisionsController.cs:36-43,106,151,165`, reset to 1000 by a polytope
  (`:117`), shown as a number on the OSD (`Scores.cs:77`). **At 0 nothing happens.**
- `GameState.Cash` exists (`:23`), earned by taxi fares (owner convention).

**The NPC's side.**
- A TALE NPC hit by the player's weapon: `CitizenCollisionRouter.cs:48-76` sends a Hit with code
  `player` (`PlayerActionClassifier`, `JoyceCode/engine/tale/PlayerActionClassifier.cs:22`);
  the code `player` is `CitizenCollisionRouter.PlayerCode`, `:31`);
  `TaleEntityStrategy._onHitEvent` (`:86-98`) reports the `assault` world action and switches to
  `flee` (`FleeStrategy`, 2× speed for 10 s, along a fallback two-point route from the NPC's *start*
  position, `:716,744-775` - not necessarily away from the player). `assault`
  (`nogame.interactions.json:154-170`): trust −0.25, fear +0.25, anger +0.15, fact `hit_me`,
  witnesses within 25 m (`saw_assault`); **cooldown 3 game minutes with `repeatScale` 0** - a
  second punch within that time changes nothing (`PlayerInteractions.Apply`, `:52-61`).
- Hit events exist only because the NPC's behaviour forwards `OnCollision` to
  `CitizenCollisionRouter.Dispatch` (`TaleConversationBehavior.cs:115-134`).
- The strategy is **event-driven only** (`AOneOfStrategy.cs:49-204`, no per-frame method).
  `_capturePreInterruptStrategy` (`TaleEntityStrategy.cs:128-141`) skips only flee/recover;
  `GiveUpStrategy` (`:144-187`) and `_onInterruptEvent` (`:102-112`) know the four parts;
  `OnDetach` triggers `TriggerStrategy(null)` (`AOneOfStrategy.cs:93-96`), so a fragment purge
  runs the active part's `OnExit`.
- TaleEntityStrategy's parts: `activity`, `travel`, `flee`, `recover` (`:718-743`), switched by
  `AOneOfStrategy.TriggerStrategy`; behaviours are set in `OnEnter`, removed in `OnExit`.
- A TALE NPC body is a kinematic box of ±0.30 × 1.85 × ±0.15 m, detectable, **not tangible**,
  solid `Npc`, sensitive `NpcCharacterSensitive` (citizen `CharacterModelDescriptionFactory.cs:51-71`,
  `:68`; physics only within 4 m of the player). Since KAR-536 a kinematic body whose transform
  stops **rests**, and KAR-538 showed a resting body missing a sensor contact in CI. NPCs have **no hand and no weapon collider**; their
  models carry no CPU bone frames for one to follow.
- Collision layers (`CollisionProperties.cs:23-65`): `NpcMelee` (0x40) and `NpcWeapon` (0xC0)
  exist and are **used by nothing**; the player's `PlayerSensitive` already includes `NpcWeapon`.
- **Animations:** every model's `locomotion` pack holds idle, run, walk, death
  (`models/nogame.animations.json`); only `man_casual` has `full` with `Punch_LeftHand`/`_RightHand`
  - the player. The Polyperfect clip files (`models/models/people/polyperfect/`) are shared by all
  rigs: `Punch_RightHand.fbx`, `Punch_LeftHand.fbx`, `Kick_LeftFoot.fbx` are on disk. There is no
  hit-reaction clip.
- **Nothing chases.** The closest is the lift's `FollowPlayerBehavior` (straight-line steps from
  `GameState.PlayerPosition`, `PassengerFollow.Step`, walk 8 / run 24 km/h) - which keeps the
  *player's* height (`PassengerFollow.cs:52-60`). `SegmentNavigator` has no retarget.
- **Animation playback:** `AnimationDriver.Drive` loops a clip; a punch needs
  `SetAnimation(..., isOneShot: true)` (`AnimationState.cs:35`), and `AnimationSystem` holds a
  one-shot on its last frame (`:66-74`) - nothing returns it to idle by itself. Citizen model
  descriptions have no punch clip name (only the player's, `playerhover/CharacterModelDescriptionFactory.cs:15`).
- **Hearsay** carries a fixed table: six first-hand `player_fact.*` keys map to four heard facts
  (`PlayerGossip.cs:24-34`, `HeardFacts`); any other fact never travels.

**TALE's side.**
- **No storylet, request or precondition can target the player**; selection, encounters and
  claims run between NPC schedules only. The player appears in TALE as `Trust[-1]`
  (`PlayerStanding.cs:12-62`; first contact 0.15, written only by `TaleManager.ApplyPlayerTrust`),
  as `player_fact.*` properties, and as the claimer `-2` of S3 requests.
- Standing already has a "feared" reading: trust ≤ 0.05 (`PlayerStandingLevel.cs:29,32`).
- Anger starts at 0-0.1 (`TalePopulationGenerator.cs:359-423`); drifter storylets and
  `desperation.json` raise it, `universal.json` lowers it; `assault` adds 0.15, `run_over` 0.25.
- S4 storylets with an edge: `seek_revenge` (anger ≥ 0.8, no target, `escalation.json:198`),
  `defend_territory` (in group, `group.has_rival`, anger ≥ 0.5, `:310`), `offer_protection` /
  `threaten_harder` (the racket, `group_aims.json:126`, `escalation.json:56`).
- The hostile conversation branch (`player_fact.hit_me == 1`) only says "Stay away from me."
- The DES has no player (`DesSimulation.cs:482-487`); player-only interaction types have
  `conditionClassName: null`, so neither NPC-NPC selection nor the bake uses them.
- The live game reports neither storylet starts nor trust changes as events; game scripts
  (`models/tests/game/`) see narration, quest and hold events, and drive the player through test
  verbs (`TestVerbs.cs`).

## 2. Approach

### 2.1 Who starts a confrontation (live only)

> **Superseded in part (KAR-585, 2026-12-16):** who fights is now a fight style chosen by the
> NPC's group type, then its role: gang and patrol-unit members whatever their role, police
> officers everywhere, drifters and hustlers. Police start and keep fighting whatever their fear. See
> [TALE-FIGHT-STRATEGIES.md](TALE-FIGHT-STRATEGIES.md) §3.1.

A **confrontation** is one NPC fighting the player. It starts in the live game only - the DES and
the bake have no player and do not change (gate: the scenario bake stays byte-identical).

**Why "anger above fear" cannot be the rule.** Anger starts at 0-0.1, fear at 0.05-0.2 (drifter
and hustler 0.10-0.20, `TalePopulationGenerator.cs:365,417-421`). A punch adds fear +0.25 but anger only +0.15, a
run-over fear +0.35 and anger +0.25, and a second punch within 3 game minutes adds nothing
(§1). Every act of the player widens the gap between fear and anger: a victim of the player is
always more afraid than angry. The first draft's rule could not fire from anything the player
does (review finding 1). How a victim reacts to violence is not a matter of numbers crossing,
it is a matter of **temperament** - and TALE knows the NPC's role.

**T1 - hitting back (on the hit).** Each role gets a reaction to violence, `onAssault`, in
`nogame.roles.json` (`RoleDefinition`): **`fight`** or **`flee`** (default). When the player hits
an NPC whose role fights - recommended: drifter and hustler (§5 D3) - and whose fear after the hit
is still **≤ 0.5**, it enters the confrontation instead of fleeing. A worker or merchant flees as
today. A drifter at fear 0.10-0.20 is at 0.35-0.45 after the punch and fights; a second punch is
then no `assault` (its 3-minute cooldown adds nothing) but self-defence inside the fight (§2.4,
+0.25), and it flees. Decided in `TaleEntityStrategy._onHitEvent`, where the hit is reported
anyway.

**T2 - the grudge (on a later meeting).** About once a second, a materialised TALE NPC within
15 m of the walking player whose role fights confronts the player if it holds a grudge: it has
`player_fact.hit_me` or `ran_me_over`, its trust in the player is "feared" (≤ 0.05,
`PlayerStandingLevel.cs:29`), and its fear is ≤ 0.5. The player who punched a hustler and walked
away meets it again later. A fighting role with a grudge needs no anger threshold: its fear
already decided - hitting back once more is in character.

**T3 - backup (a gang).** When a confrontation starts, members of the instigator's group within
25 m join if the player's standing with that group ≤ **−0.3** (S1) and their own fear ≤ 0.5 -
whatever their role: they back up their own. Note the arithmetic: `Regard(0) = −1` with prior
weight 1 (`PlayerStanding.cs:79,90-94`) makes the standing −0.5 after the first punch at *any*
member, whatever the group's size - so for a fighting victim in a group, backup is the rule, not
the exception. That is intended (a gang backs up its own); the cap of two backups bounds it, and
B-a reports how often it happens.

**T4 - the racket (WP B-d).** A criminal group whose `offer_protection` the player refused (S3
trust-gated request) sends `threaten_harder`'s enforcer to the player. That needs the S4 request
plumbing to name the player as the target; it comes after the first fight works.

**Not now:** never while the player drives (the ship), talks, carries a passenger, or is knocked
out; never an NPC in a conversation, fleeing or recovering (a held passenger is dematerialised,
`TaleSpawnOperator.cs:54,64`); at most **one** instigator and **two** backups at a time; an NPC
that confronted the player does not again for **2 game hours** - **every** confrontation's end
stamps this cooldown, whatever started it (T1, T2 or T3).

**Measured before fixed (B-a):** how many materialised NPCs of a typical cluster belong to
fighting roles, how often T2 would fire after one or two punches, how often T3 finds backup. The
aim is "rare, but it happens"; if T2 never fires, the named fallback is to drop its trust
condition to "has `hit_me`".

**The driver.** The strategy is event-driven; the once-a-second rule (T2) runs in
`TaleModule._onSocialFrame` (`TaleModule.cs:530`, the method at `:765`) - it runs every frame
and throttles itself to the game-minute social tick, so the rule gets **its own one-second
throttle**, placed after the `_tryGetGameNow()` null return. While the player walks
(`GameState.PlayerEntity`), it enumerates the materialised TALE NPCs (`TaleNpcId` +
`Transform3ToWorld`, as `PlayerActionReporter._materialisedTaleNpcs` does, `:50-61`) and pushes an
event to the chosen NPC's new **`ConfrontEventPath`** (the shape of `EntityStrategy.cs:33-49`),
which `TaleEntityStrategy` subscribes to and unsubscribes from in `OnEnter`/`OnExit`
(`:653-673`), like `HitEventPath`. T1 and T3 start from `_onHitEvent` and from the instigator's
start.

### 2.2 The confrontation - a new strategy part

`TaleEntityStrategy` gets a fifth part, **`confront`**, entered from `activity` or `travel`:
- `_capturePreInterruptStrategy` excludes `confront` as it excludes flee/recover, so a confront
  that turns into `flee` resumes the part *before* the confrontation; `GiveUpStrategy` and
  `_onInterruptEvent` learn the fifth part; `_onHitEvent` branches on `confront` (§2.4).
- Its behaviour, **`ConfrontBehavior`**, replaces the NPC's behaviour in `OnEnter` (so the
  "E to Talk" prompt goes away during the fight), forwards `OnCollision` to
  `CitizenCollisionRouter.Dispatch` like the others, and drives the animation.
- **`OnExit` always ends it cleanly:** it emits `tale.confront.ended` with its reason - including
  `purged` when a fragment purge detaches the NPC mid-fight - and disposes its timers.

It runs a small state machine on the logical thread:
1. **Notice** (0.5 s): turns to the player; a short line above it ("You again." / "Big mistake.")
   - the player sees it coming.
2. **Approach:** straight-line steps toward the player at run speed, **on the walking floor**
   (`Loader.GetWalkingHeightAt` + `HoverSurfaceProbe`, as `WalkController` does - new work, the
   passenger's steps keep the player's height), while a ray toward the player is free of static
   geometry. Blocked, or the player more than **30 m** away, it **breaks off**.
3. **Strike:** within **1.3 m** and facing the player (§2.3), then a 1.2 s cooldown, then approach
   or strike again.
4. **Break off** when: the player boards the ship, gets 30 m away, 30 s have passed **without a
   strike** (counted from the last strike - ten strikes take about 22 s), its fear
   exceeds the ceiling 0.5 (it flees - **away from the player**, B-c: TALE's flee route today
   starts from the NPC's start position), or the player is knocked out (§2.5).

A player who runs round a corner gets away - a fair outcome for a straight-line approach.

### 2.3 The strike, the damage

- **Animation:** every NPC pack - the 12 `locomotion` packs and `man_coat_winter`'s
  `locomotion_hardday` - gains `Punch_RightHand.fbx` (§5 D2), the shared Polyperfect clip;
  `man_casual`'s `full` has it already. Of the 14 `ac-` collections (one per model and pack,
  `GameConfig.cs:161-163`) **13 re-bake**; each grows its SSBO by one clip, and `Punch` lands
  between `Idle` and `Run` in the alphabetical layout - `FrameNos` is global, so no code breaks;
  Wuka needs its two builds. The citizen model description gets a `PunchRightAnim` (the player's
  field name); `AnimationSelectionTests` gains "every pack has a strike clip".
- **Playback:** `SetAnimation(..., isOneShot: true)`, and back to idle explicitly when it ends
  (a one-shot holds its last frame). The **contact frame** comes from the clip - the player's
  punch starts at frame 15 and is armed for 23 frames; the NPC uses the same clip and the same
  window.
- **A logical hit test, no NPC hand:** at the contact frame the player is hit if within 1.6 m and
  ±60° in front - deterministic, testable, and independent of contacts (§1, KAR-538). The
  `NpcMelee` layer stays unused (§8).
- **Damage:** **100** per hit on the 1000 scale (ten hits knock out a player who does nothing;
  vehicle contacts do 2-17) - §5 D4. Feedback: the OSD number, a short red flash, an event
  `player.hit`.

### 2.4 The player fights back

- **The player's punch on an attacker is a logical hit test too** (round 1, finding 2): an
  attacker stands still while it strikes, its kinematic body at rest, and a resting body can miss
  the hand's sensor contact (KAR-538). **The hook:** `WalkController` publishes each punch as an
  event **`player.punch`** (position, facing, a punch number) where it arms the hand
  (`WalkController.cs:452`); its state is private today. The confrontation tests its attackers
  against it - within 1.6 m and ±60° in front of the player - once per punch number.
- **One punch, one count** (round 2, finding 1): a *moving* attacker's body still gets the hand's
  contact, so the same punch would arrive twice - the router's Hit and the logical test - and with
  `defend_self`'s cooldown 0 add fear twice. In `confront`, `_onHitEvent` **ignores router Hits
  carrying `PlayerCode` - and returns before anything else**, in particular before
  `_reportIfPlayer`, which would otherwise report a fresh `assault` (its cooldown long over):
  `_onHitEvent` ends a conversation and reports before it looks at the strategy
  (`TaleEntityStrategy.cs:86-98`). The logical test is the only source in a fight. Everyone else
  keeps the contact path; vehicles go to `CrashEventPath` and no NPC weapon exists, so nothing
  else is swallowed.
- **Self-defence, not an assault:** `_onHitEvent` (or the logical test) reports a new
  `PlayerAction.DefendSelf` (`PlayerActionClassifier.cs:57-62` maps it to the interaction
  `defend_self`): fear +0.25, no trust change beyond what the fight cost, no `hit_me`, **cooldown 0
  and `repeatScale` 1** (so the second and third punch count), and witnesses note `saw_fight`, not
  `saw_assault` (§5 D5).
- **Stagger, then fear decides:** a hit attacker stops for 0.4 s and is pushed back 0.5 m (no clip),
  and fights on while its fear is ≤ 0.5. A provoked drifter (T2) at fear 0.15 takes two punches
  (0.40, 0.65) and flees at the second; one that the player's first punch started (T1, fear
  already 0.40) flees at the next one. Part 2 of the CI script (T2) asserts exactly two.

  > **Superseded (KAR-587, 2026-12-16):** fear no longer ends a fight once it started. Each landed
  > punch costs the attacker 100 of its 500 fight health; at 0 it goes down for 6 s, gets up and
  > resumes its routine (`lost_to_player`). Only a backup with no fight style of its own still flees
  > for fear. See [TALE-FIGHT-STRATEGIES.md](TALE-FIGHT-STRATEGIES.md) §3.2-§3.3.

### 2.5 When the player loses

At health 0 the player is **knocked out** (§5 D1, recommended): the screen fades for 3 s
("You were knocked out."), the attackers break off and walk away, the player gets up where they
fell with health 300, and the instigator **takes 20 % of the player's cash** (its wealth rises -
a mugging). Health reaching 0 is detected in **one place**, once per logical frame, for both
sources (fists and vehicle contacts - `DriveCarCollisionsController._decreaseHealth`, `:36-43`,
already runs from event handlers on the logical thread, `:101-107`); the damage sites only lower
the number. No game over, no reload. **In the ship** (a crash brings health to 0): the screen
fades the same way, the player stays in the ship with health 300, nothing is taken - there is no
one to take it.

### 2.6 The outcome in TALE

Three new player-only interaction types (`conditionClassName: null` - `InteractionTypeRegistry.
EvaluateConditions` skips them, `:72-77`, so the DES and the bake never use them), applied through
the S1 pipeline (`PlayerActionReporter` → `PlayerInteractions`):

| Outcome | NPC (attacker) | Witnesses |
|---|---|---|
| **`beat_player`** - the player was knocked out | anger −0.3, reputation +0.1, wealth + the cash taken | `saw_player_beaten` |
| **`lost_to_player`** - the attacker fled | fear +0.2, reputation −0.1 | `saw_player_win` |
| **`fight_broken_off`** - distance, ship, time | anger −0.1 | — |

**Who tells the story** (rounds 1 and 3): hearsay travels only from an NPC that knows the player
and holds a strong opinion - `PlayerGossip._tellingOf` takes first-hand facts only when
`PlayerTrust.Knows` (`PlayerGossip.cs:47-57`), and a teller needs `|Relay·Regard| ≥ 0.15`
(`:125`, `PlayerHearsay.cs:127`). A bystander with no trust entry, or one at first contact
(`Regard(0.15) = 0`), never tells. **The attacker does:** it knows the player at trust "feared"
(Regard about −1). So the outcomes carry a **fact on the attacker** - `lost_to_player` →
`player_fact.lost_to_player`, heard as `fights_back`; `beat_player` → `player_fact.beat_him`,
heard as `got_beaten` - and `PlayerGossip`'s table and `HeardFacts` gain those two mappings. The
witness facts (`saw_fight`, `saw_player_beaten`, `saw_player_win`) stay local: what a bystander
says when the player talks to it, not hearsay. The new greetings get their own gates,
`heard_fights_back == 1` ("Heard you can handle yourself.") and `heard_got_beaten == 1`, each
still guarded by `met_player == 'false' && heard_weight >= 0.2`, placed **after `at_war` and
before `group_warm`/`group_cold`** (`tale.generic.json:90-92`, the same in `tale.tag.routine.json`
and every script with the branch): the attacker tells its close ties first (`TellCloseTies`,
`PlayerGossip.cs:137-160`), i.e. its groupmates, and after one punch their group's standing is
−0.5 (§2.1) - they would land in `group_cold` and never hear of it otherwise.

**Bystanders of a fight get no trust entry:** `_applyTrust` with delta 0 would still create
`Trust[-1]` at first contact (`PlayerInteractions.cs:110`) and make every bystander "know the
player"; a zero delta skips the write and still counts as applied (`Report` applies witnesses only
if the victim's result is `Applied`, `:131`). No existing player interaction has a zero trust
delta, so nothing changes for them. A bystander given a fact is still marked as having met the
player (`_setFact` → `MarkPlayerContact`, `:256-260`) and is saved - accepted. Trust does not move
further by the outcome - the fight already put it at "feared".

### 2.7 Test verbs and events (headless, in CI)

- **Reported** (plain events, on in the shipped game): `tale.confront.started` (npc id),
  `tale.confront.strike` (npc id), **`tale.confront.hit`** (`<npc id>:<punch no>` - a punch of the
  player's that *landed* on an attacker; `player.punch` fires on every punch thrown, and with the
  stagger pushing the attacker back some miss), `tale.confront.ended` (`<npc id>:<reason>` -
  `knockout`, `fled`, `distance`, `ship`, `timeout`, `purged`), `player.hit` (damage),
  `player.knockedOut`. Their names are constants of a `ConfrontEvents` class linked into the
  tests, and `TestVerbsTests.NoVerbEventLiesBelowAnother` scans it (the test only sees the
  constants it is given).
- **Verbs:** `test.player.punch` presses and releases `<fire>` a few frames apart (released in the
  same frame, the punch is lost); `test.tale.approach "<selector>"` walks the player up to a ready
  NPC (moving, not placed - KAR-538); `test.tale.provoke "<selector>"` gives the nearest ready NPC
  of a fighting role a grudge (trust 0, `hit_me`) for T2 - made-up state like `test.tale.need`,
  never the confrontation itself. It also **sets fear to 0.15** and skips any NPC in a
  confrontation cooldown or already part of a fight; `test.tale.approach` does the same for a
  fighting role (part 1, T1: storylets raise fear before the player arrives - `escalation.json:22,174`,
  `group_aims.json` - and a hustler above 0.25 would flee from the first punch instead of hitting
  back), so the number of punches a test asserts does not depend on
  which NPC is nearest (an earlier attacker or an `saw_assault` witness is already more afraid).
- **Scripts and the CI budget** (round 2, finding 3): the game-scripts job runs 10 scripts in about
  4.5 min, most of each script's ~27 s being the game's start. So the fights are **one script,
  one process**, `models/tests/game/tale-confront.json`: (1) punch a hustler - it hits back (T1),
  the player does nothing and is knocked out, gets up with 300; (2) a provoked hustler (T2) walks
  up, the player punches back until it flees (`lost_to_player`); (3) another provoked one walks
  up, the player boards the ship, it breaks off - about 60-80 s after the start. To stay under
  the 5 min the owner set for the job (decision D4 of `docs/roadmap/done/HEADLESS-GAME-SCRIPTS.md`),
  `tests/run-game-scripts-ci.sh` runs its scripts in **two lanes**: a save and its
  load stay in one lane; each lane runs in the background and the script `wait`s for both and
  aggregates their exit codes (today `run()` sets a flag in the parent shell); the fight script
  shares its lane with the short ones; each script may override the 180 s timeout (the fight
  script gets 300 s - two world generations on the runner's 4 vCPUs contend). Separate rwpaths, no
  ports, no writes under the repo: two processes do not collide. The measured job time is the
  gate. The backup script (T3, B-d) runs in CI only if the job stays under 5 min; otherwise
  locally before each PR.

### 2.8 T4 - the racket, designed (KAR-548, addendum 2026-12-06, revised after review round 6)

§2.1 said the racket needs "the S4 request plumbing to name the player as the target". Measured:
it does not fit that plumbing. `offer_protection` (`group_aims.json:126`) is a **claim** on a
merchant's `protection` request, and `threaten_harder` (`escalation.json:56`) posts a `threat`
request to the pool - both are one NPC's need answered by another, resolved in the DES. The racket
against the player is the **group's** initiative toward someone who asked for nothing. So T4 is
the live twin of those storylets, not a use of them: they stay as they are (NPC against NPC).

**Who offers.** Any member of a **criminal** group - typed by means, not role
(`nogame.group-types.json`: mean wealth ≤ 0.3, morality ≤ 0.4; 8 of 12 baked groups), so
hustlers and workers as well as drifters. The gate reads `props.npc.group_type == 'criminal'`
(already injected, `TaleNarrationBindings.cs:289`), not `func.npcGroupType()`.

**Where the offer lives.** `ConversationScriptResolver` picks `tale.tag.{tag}` **before**
`tale.role.{role}` (`ConversationScriptResolver.cs:24-47`), and every routine storylet carries a
tag with a script - so a gate only in `tale.role.drifter.json` is almost never reached. The gate
and the `racket_offer` / `racket_paid` / `racket_refused` nodes go into `tale.generic`,
`tale.tag.routine`, `tale.tag.economic`, `tale.tag.rest`, `tale.tag.eating` and
`tale.role.drifter` - after the request offers and `at_war`, before the S4b greetings and
`group_warm`/`group_cold` (`ConversationOfferTests` extended to these files). The gate: the
group's racket status is `none` or `lapsed`, and `props.player.cash >= 40`. While it is `paid`, a
member greets: "You're paid up. Nobody touches you." (`racket_paid_greeting`, same files).

> "Nice ride you've got. Shame if something happened to it. Forty a week, and {group} makes
> sure nothing does."
> - "Fine. Forty." → `tale.pay` id `protection`, amount 40 → "Smart. See you next week."
> - "Get lost." → `tale.interact` `refused_protection` → "Your call. Watch your back."

**Code, not only data:** `PlayerConversation.PaymentInteractions` gains `protection` - today
`Pay` refuses every id but `pay` and `bribe` (`PlayerConversation.cs:43,99`), and the player would
hear "Smart." and pay nothing.

**The status** is the group's, read from its members' facts, which live on the NPC who took the
money or heard the refusal (saved with it - an NPC with a `player_fact` is never forgotten, S0):
`player_fact.protection_day` / `player_fact.protection_refused_day`, each the **game day number**
of the act. A new kind of value beside the count facts, so it is written by a new
`TaleManager.StampPlayerFact(npc, key, value)` that goes through `MarkPlayerContact` (a direct
write trips `_checkPlayerFlag`, `TaleManager.cs:1322`), never through `_addProperty` (clamps to
[0,1]). Readers are table-driven (`PlayerGossip`, `PlayerHearsay`, `PlayerStandingLevel`), saves
write all properties as floats, narration gets the number as a prop (its "== 1" comment updated).
Status: `paid` if a member's paid day is within 7 game days; else `refused` if a refusal is within
7 days and newer than the last payment; else `lapsed` if there ever was one, `none` otherwise.
`TaleManager.GetGroupRacket(clusterIndex, groupId, gameNow)`, cached per (cluster, group) per
driver tick; `props.npc.group_racket` for the scripts. Regrouping (`RedetectGroups`) moves a
fact-bearer with its facts - the racket follows the NPC, not the old gang; accepted.

**The interactions** (`nogame.interactions.json`, player blocks):
- `protection`: trust +0.05, `wealthPerCash` 0.002 (routed by `Apply`, `PlayerInteractions.cs:69`),
  cooldown 0 - it is weekly by status, not by cooldown; the racket code stamps the day.
- `refused_protection`: anger +0.2; the refusal sets the refuser's trust to 0 ("feared") through
  `ApplyPlayerTrust` with −1 (the one writer; clamps). No witness block. Note the standing: with
  hearsay prejudice and other members who know the player the group's standing lands between
  −0.31 and −0.43 (`PlayerStanding.cs:36-42,79-82`) - **T3 backup is likely, not certain**.
- **No hearsay in T4:** other members learn of it only through the group status; the greeting
  lines are the visible trace.

**The enforcer (T4 driver).** `_lookForGrudges` gains a second rule beside T2: a materialised NPC
of a **fighting role** within 15 m of the walking player, fear ≤ 0.5, not in cooldown, whose
group's status is `refused` → `ConfrontEventPath` with code `racket`. `_onConfrontEvent` gets a
`racket` branch (today every non-`backup` code re-checks `HoldsGrudge`, `TaleEntityStrategy.cs:157`)
that checks `ConfrontationRules.EnforcesRacket(npc, role, status)` and calls `_mayConfront`. One
instigator, T3 backups, the 2-hour per-NPC cooldown and the B-c outcomes apply unchanged; the
driver is silent while a conversation runs (`TaleModule.cs:780`) and resumes a second after it
ends - so the offerer, if it fights, is usually the first enforcer. **Rate:** at most one racket
fight per group per game day (a per-group stamp beside the per-NPC cooldown) - else N fighting
members give N fights per 2 hours for a week (R4). The racket ends when the 7 days pass, or the
player pays any member (status `paid`).

**Not now:** no proactive approach (S5's "an NPC approaching the player"); no collection by an
NPC ("next week" = the next offer after the week); one fee for every group.

**Tests.** xUnit: the status from stamped facts (paid, refused, newer of the two, the 7-day lapse,
any member, cache); `StampPlayerFact` marks contact; `protection` is a payment; the gate order in
all six scripts. Game script part 5 (new verbs): `test.tale.talkTo gang:` - a member of a
criminal group of a fighting role, no groupmate within 30 m, whose resolved script carries the
gate; press "2" ("Get lost.") → `tale.confront.started <npc>` within 15 s. Part 6: another gang,
press "1" → a new event `tale.paid <npc>:<amount>:<cashAfter>` (in a `TaleEvents` class the
`NoVerbEventLiesBelowAnother` scan sees) with the cash 40 lower, and no `started` within 15 s
standing beside it.

**Decided (owner, 2026-12-06): R1 and R4 as recommended; R2 the gang walks up; R3 until paid.**
The walk-up (R2) and the open-ended refusal (R3) change the design above: the offer is made by a
gang member who approaches the player (a walk-up, to be designed in §2.9 so S5 can reuse it), and
the `refused` status has no 7-day lapse - it holds until a payment is newer than the refusal.

**Owner decisions (R1-R4) as asked, recommended first:**
- **R1 fee:** 40 per 7 game days (a taxi fare is 30 + 1 per 10 m, `TaxiFare.cs:18,21` - a 500 m
  ride pays 80; half a ride a week). Alternatives: a share of the player's cash; per-group fees.
- **R2 the offer:** in dialogue only, from any criminal-group member the player talks to.
  Alternative: the gang walks up and offers (needs S5's approach behaviour first).
- **R3 refusal lasts:** 7 game days of enforcers, or until paid. Alternative: until paid, forever.
- **R4 rate:** at most one racket fight per group per game day. Alternative: only the per-NPC
  2-hour cooldown (a gang of five can then start five fights in two hours).

### 2.9 The walk-up and the racket as decided (KAR-548, owner R1-R4; revised after round 7)

The owner chose the walk-up (R2) and an open-ended refusal (R3). This section replaces §2.8 where
they differ; the rest of §2.8 (status from stamped facts, `StampPlayerFact`, `PaymentInteractions`,
the `racket` enforcer branch, one racket fight per group per game day) stands. **§2.8's gate in
six routine scripts is dropped** - the gang brings its own script (below), and three of the six
(`tale.tag.economic/rest/eating`) have no branching entry at all (round 7, finding 3).

**The conversation start, factored.** `TaleConversationBehavior.OnAction` and `TaleWalkBehavior`
carry the same sequence (`RecordConversation` → `InjectNpcProps` → `ResolveScript` → `BeginSession`
→ `ConversationTimeout` → `TriggerConversation`), but each owns its watcher's end callback.
`TaleConversationStarter.Start(npcId, Action onEnded, string scriptOverride = null)` does the
sequence and **returns** the `ConversationTimeout`; each owner stores it and disposes it in
`OnDetach` as today. With an override it skips `GetCurrentStorylet`/`ResolveScript`.

**May a walk-up start?** Not `Narration.MayConverse()` - it stays true during a conversation, and
a new conversation silently replaces a running one (`NarrationManager.cs:134,482,506`). The test
is `TaleNarrationBindings.Session == null && NarrationManager.IsIdle()`, checked when the walk-up
is dispatched and again right before `Start`.

**The `walkup` part** (a sixth TALE strategy part, `WalkUpStrategyPart` + `WalkUpBehavior`; events
`tale.walkup.started <npc>:<kind>`, `tale.walkup.talking <npc>:<kind>` (kind `racket` or `ask`, KAR-607),
`tale.walkup.ended <npc>:<reason>` -
"approach" is taken by the test verb where the *player* walks up):
- notices (0.5 s), walks at walking pace on the walking floor with `ConfrontBehavior`'s floor and
  line-of-sight code (shared), stops at 1.5 m, faces the player, starts the conversation;
- (KAR-562) neither walker steps across a **ledge**: a step whose walking floor differs by more
  than `PlayerApproach.MaxStep` (0.5 m) from the last one breaks off as `blocked`, traced as
  "stops at a ledge". Walking straight at the player, an NPC once walked off a 3.8 m block edge in
  CI; from below the floor probe (2 m up) never found the way back, and the edge hid the player.
  The test verbs that walk the player up to an NPC choose a side the NPC can walk straight from;
- (KAR-577) nor does it start from a spot with **no floor under it** (`PlayerApproach.StandsOnNothing`:
  feet more than 1 m above the walking floor). It breaks off as `blocked`, traced as "walk-up
  cannot start". The first step would otherwise sink it to the floor below, under a deck and out of
  sight (CI: 4.7 m; why such spots exist is KAR-578). `test.tale.nearGang` picks no such NPC;
  and (KAR-609) holds the one it picks standing (test state), so the straight walk it checked is the
  one the NPC walks up. A member walking on during the walk-in started 5.9 m from the player on
  another line and met a 2.2 m rising step there. Once the player stands, it warns if that line is
  no longer clear;
- **breaks off** before talking if: the player boards the ship, is knocked out, is > 30 m away, a
  conversation or narration starts (the test above), or 30 s pass;
- **during** the dialogue it keeps the NPC standing facing the player and ends it itself - the
  stander's 12 m `OutOfRange` does not apply to an `ABehavior`: player > 12 m or in the ship →
  `CancelConversation`; when the script ends (the watcher's callback) → the part gives up;
- on `OnExit` (incl. purge) it cancels a conversation whose `Session.NpcId` is its NPC, and does
  **not** call `Confrontations.End` (that cooldown would block the offerer from enforcing).
- plumbing as §2.2 did for `confront`: `_capturePreInterruptStrategy` excludes `walkup`,
  `_onInterruptEvent` and `_triggerUnlessInterrupted` leave it alone, `GiveUpStrategy` resumes the
  part before it; a punch on a walking-up gang member goes through T1 (`_mayConfront("hit back")`)
  and its resume target is the part **before** the walk-up (no re-offer after the fight).
- **one walk-up at a time:** `RacketBook.WalkingUp` (npc id or −1), set in `OnEnter`, cleared in
  `OnExit`; the drivers return while it is set. `_onConfrontEvent` keeps requiring
  activity/travel, so a walking-up NPC never becomes a backup.
- **the purpose** is an interface, so S5 can reuse the part: `IWalkUpPurpose { string Script;
  void OnStarted(npc); void OnTalking(npc); void OnEnded(npc, reason); }`; the racket's purpose
  stamps `RacketBook.StampApproach` on **start** - one try per gang per game day; a walk-up that
  breaks off costs the day (else the driver would send the same NPC again a second later, round 8).

**The drivers, one pass, in priority order** (`_lookForGrudges`, once a second, nothing while a
conversation/narration runs, a confrontation or a walk-up is active): **grudge** (T2, 15 m) >
**racket fight** (T4, 15 m, status `refused`, not enforced today) > **offer** (25 m). The offer:
the nearest materialised member of a criminal group - preferring a fighting role - in its routine,
whose group's status is `none`, `lapsed` **or `refused`**, not approached today, and the player
has at least 40 in cash → `ConfrontEventPath` code `offer` → `walkup` with the racket purpose.
So a player who refused meets, per gang and game day, at most one enforcer and one renewed offer -
the way to settle without a gate in the routine scripts. **Order:** within 15 m the fight comes
first (racket > offer); the renewed offer then comes from another member (the enforcer is in its
2-hour cooldown, and the driver skips cooled-down NPCs) or from 15-25 m. The offerer itself is
not dispatched while its walk-up runs (`WalkingUp`); after "Get lost." it is usually the first
enforcer a second later (its `OnExit` stamps no confrontation cooldown).

**`tale.racket`** - registered in `models/nogame.narration.json` `scripts` (an `__include__` of
`tale/conversations/tale.racket.json`, like the other `tale.*` scripts); an xUnit fact parses it
with `NarrationScript.FromJson` and checks the choices (`TaleScriptsLoadTests` loads test scripts,
not narration). `props.npc.group_racket` is injected by `InjectNpcProps` (both start paths run it)
and listed in `_injectedKeys`, computed with `GetGroupRacket(..., GameNow())` at talking time, not
the driver's cached status. Its entry branches on it, with an `else` (an NPC regrouped out: `none`):

> (`none`/`lapsed`) "Nice ride you've got. Shame if something happened to it. Forty a week, and
> {group} makes sure nothing does." / (`refused`) "Changed your mind? Forty, and we forget it."
> - "Fine. Forty." → `tale.pay` `protection` 40 → "Smart. See you next week."
> - "Get lost." → `tale.interact` `refused_protection` → "Your call. Watch your back."

Ending the dialogue without a choice is no answer: nothing is stamped.

**The status (R3):** `refused` while a refusal is newer than the last payment - no lapse; `paid`
within 7 game days of the last payment; `lapsed` after; `none` before.

**Intended, stated:** a walk-up during an on-foot request quest is allowed (the gang does not
care); a passenger in the car rules it out (`PlayerEntity != 1`).

**Save/load:** a walk-up is transient (like a fight, §4). A conversation is not restored on load
(`NarrationManager._onAfterLoadGame` is a stub) but `TaleNarrationBindings.Session` survived it -
a save during any TALE dialogue silenced the drivers after load. Fixed here: `TaleModule`'s
after-load clears `Session`.

**Test setup.** The player starts with 0 cash (`GameState.cs:23`), so a verb `test.player.cash
<n>` sets it (setup, like `mode`). A new step kind `expectNo` in `ScriptRunner`
(`TestSession.ExpectNoEvent`) asserts that something does not happen within a time - in
`_stepKinds`/`_knownStepKeys` and the dispatch, `timeout` as the window; it does **not** satisfy
KAR-433's "a script must expect something" (only a positive `expect` does), and it lands in the
same PR as the first script using it. Script part 5:
cash 100 → `test.tale.nearGang` (walk to 20 m of a fighting-role member of a criminal group with no
groupmate within 30 m; its fear pinned at 0.15 like `provoke`, or a member above 0.5 would not
enforce) → `tale.walkup.started` → `tale.walkup.talking` → press "2" →
`tale.confront.started <same npc>` within 15 s → board the ship → `ended :ship`. Part 6, another
gang: press "1" → `tale.paid <npc>:40:<cashAfter>` (a `TaleEvents` constant) → `expectNo`
`tale.confront.started` for 15 s standing beside it. xUnit: the status with R3, the per-group
stamps and `WalkingUp`, the starter's override path, the driver priority (a pure chooser),
`tale.racket` parses and its choices map to `protection`/`refused_protection`.

## 3. Work packages

| WP | Content | Depends on |
|---|---|---|
| **B-a** | `onAssault` in the role registry; `ConfrontationRules` (T1, T2, limits, cooldown; xUnit); the `confront` part and `ConfrontBehavior` with notice, approach on the walking floor, break-off, clean `OnExit`; the strategy plumbing of §2.2; the driver in `_onSocialFrame`; the reported events; `test.tale.approach`, `test.tale.provoke`; the measurement of §2.1. | — |
| **B-b** | The strike: `Punch_RightHand` in every NPC pack (13 `ac-` re-baked, size measured), one-shot playback, the logical hit test, damage, `player.hit`, the knockout at health 0 (on foot and in the ship). | a |
| **B-c** | Fighting back: `player.punch` from `WalkController`, `PlayerAction` values for `DefendSelf` and the three outcomes, `cashPaid` carried through `PlayerInteractions.Report` and `TaleManager.ReportPlayerAction` (for `beat_player`'s wealth), the logical hit test on attackers (the only source in `confront`), `DefendSelf` / `defend_self`, stagger, fear decides, flee away from the player; the outcomes, their witness facts, the hearsay wiring and greeting gates, no trust write at delta 0; `test.player.punch`; `tale-confront.json` and the two lanes in CI. | b |
| **B-d** | Backup (T3) and the racket (T4); script 4. | c |
| **B-e** | Docs (TALE ARCHITECTURE, REFERENCE, the roadmap's S4b, EXPECT_IMPLEMENTATION), acceptance in the windowed game by the owner. | a-d |

### 3.1 As built: B-a (KAR-541, 2026-12-06)

- **Built as planned:** `RoleDefinition.OnAssault` (drifter, hustler fight - 9.1 % of a
  population by role weight, so about six of 70 NPCs near the start), `ConfrontationRules` and
  `ConfrontationBook` (`JoyceCode/engine/tale/Confrontation.cs`), the fifth part
  `ConfrontStrategyPart` with `ConfrontBehavior` (notice, approach at 18 km/h on the walking floor
  with a line of sight, break-off at 30 m / ship / 30 s / fear / blocked / purge), T1 in
  `_onHitEvent`, T2 via `TaleModule._lookForGrudges` → `ConfrontEventPath`, `ConfrontEvents`,
  the verbs `test.tale.approach` and `test.tale.provoke`.
- **Moved forward from B-c:** `test.player.punch` (faces the target, punches up to three times
  until it lands) and the **two lanes** of `tests/run-game-scripts-ci.sh` - so
  `models/tests/game/tale-confront.json` runs in CI from B-a on (the set: 11 scripts, ~105 s
  locally).
- **Found while building, fixed here:** a route that arrives asynchronously switched a fleeing,
  recovering or confronting NPC to `travel` (a confrontation ended as `purged`); such arrivals
  now become what the NPC resumes afterwards. `GiveUpStrategy` ignores a give-up from a part that
  is no longer active (a stay timer queued just before the switch). A vehicle hitting the attacker
  ends the fight with the reason `crash` - also the player's ship, boarded beside it.
  *Corrected by KAR-551:* the deferral held only while the interruption RUNS. Once its part has
  given up, the route or activity that give-up asked for is taken, not deferred; deferred, it
  left the NPC in the ended part for good (a backup that had been walking broke off at the ship
  and never reported its end - part 4 of `tale-confront` failed 6 of 8 runs). And a fight or a
  walk-up is never culled by distance (`Behavior.MaxDistance`): with `MaxDistance` = the 30 m
  break-off distance, `BehaviorSystem` stopped calling the behaviour exactly where it would have
  broken off. And `tale-confront` now starts with `test.world.traffic off`: any vehicle touching an
  attacker ends its fight (`crash`), and a passing NPC car did so mid-script in 1 of ~25 runs.
- **Found while building, fixed separately:** the player's punch never hit an NPC - NPC colliders
  were centred on their feet (KAR-542, #257). Some NPCs stand up to a metre below the walking
  floor, where a punch passes over them (KAR-544, open); `test.tale.approach` picks level spots
  (±0.3 m). A flaky save/load lift script (KAR-543, open).

### 3.2 As built: B-b (KAR-545, 2026-12-06)

> **Since KAR-600 (combat C1, 2026-12-18)** the strike first winds up for 0.5 s (the punch clip's
> frames 0-15, then the cocked fist; `tale.confront.windup`), is tested 0.1 s after the arm comes
> forward, and strikes come 1.8 s apart. See `TALE-FIGHT-STAGE-C.md` §2.1.

- **The strike:** within 1.3 m the attacker plays `Punch_RightHand` once from frame 15 (where the
  player's punch starts), tests the hit 0.1 s in (`ConfrontationRules.StrikeLands`: 1.6 m, ±60°),
  and returns to idle after 0.5 s; the next strike comes 1.2 s after the last one started. A hit
  costs the player 100 (`player.hit`, a red "-100" on screen). The 30 s timeout counts from the
  last strike.
- **The clip:** `Punch_RightHand.fbx` in the 13 packs that lacked it; the 14 current `ac-`
  collections grew from 28.8 MB to 30.8 MB (+2.0 MB, +7 %). `AnimationPackCompletenessTests`
  requires a strike clip in every pack.
- **The knockout:** `nogame.modules.fight.KnockoutModule` (root scene) watches the health once per
  logical frame for every source; at 0 a see-through band shows for 3 s ("You were knocked out."
  and, under it, the last hit - KAR-570: a dark screen hid the scene and said nothing of the cause;
  every damage site notes itself with `KnockoutModule.NoteHit`, `engine.tale.KnockoutCause` words it),
  attackers break off (`knockout`), the player gets up with 300, and on foot the first attacker
  takes 20 % of the cash (`LastMugging`, for B-c's outcome). `player.knockedOut` reports where.
- **Script:** `tale-confront.json` part 1 (punch, stand still, knocked out) and part 3 (provoke,
  board the ship); part 2 comes with B-c. Mutation-checked: with no damage the knockout never
  comes.

### 3.3 As built: B-c (KAR-546, 2026-12-06)

- **Fighting back:** `WalkController` publishes `player.punch`; each `ConfrontBehavior` judges it
  logically (the attacker within 1.6 m, ±60° in front of the player) - the only source of hits in
  a fight. A landed punch: `tale.confront.hit`, `defend_self` (fear +0.25, no trust change, no
  `hit_me`, cooldown 0, witnesses `saw_fight`), a 0.4 s stagger 0.5 m back; above fear 0.5 the
  attacker flees - **away from the player** (also for anyone the player punches, who used to run
  along a fixed route from its start position). Since KAR-571 along the pavement lanes
  (`builtin.modules.satnav.FleeWalk`, ~40 m, waypoints at the lanes' walking heights); the 30 m
  straight route it replaced ran through buildings and under rising streets, and is left only
  for an NPC with no walking lane near it.
- **Outcomes:** `beat_player` (with the mugged cash, `cashPaid` now carried through
  `Report`/`ReportPlayerAction`), `lost_to_player`, `fight_broken_off`; the attacker's facts
  `beat_him` / `lost_to_player` travel as `got_beaten` / `fights_back`; greetings gated before
  `group_warm`/`group_cold` in `tale.generic` and `tale.tag.routine`. A zero trust delta writes no
  entry (bystanders of a fight stay strangers).
- **Found while building, fixed here:** the approach stepped exactly to the strike range and
  converged on 1.3000001 m - the attacker stood there and never struck (measured, 1 run in ~3
  under load); it now steps 0.1 m inside. `test.player.punch` counts a logical hit in a fight
  and stops once a fight it started is running (a late hit report under load made it punch
  again and scare the attacker off).
- **Script:** `tale-confront.json` parts 1-3; 12 of 12 under load. Mutation: the punch reported as
  `assault` (its cooldown swallows the second) - the attacker does not flee, part 2 fails.

### 3.4 As built: B-d T3 - backup (KAR-547, 2026-12-06)

- **The rule:** when a confrontation starts (T1 or T2), the instigator tells its materialised
  groupmates within 25 m (`ConfrontEventPath`, code `backup`). Each, if it is in its routine
  (activity or travel), not talking and not Tier 2, joins when `ConfrontationRules.BacksUp`
  holds - grouped, the player's standing with the group ≤ −0.3, its own fear ≤ 0.5, any role.
- **The book:** `ConfrontationBook.TryBeginBackup` - only into a running fight, at most two
  backups beside the one instigator, the same 2-hour cooldown stamped by every end.
  `Instigator` names who started it; on a knockout the **instigator** takes the cash (a backup
  only if the instigator is gone). Backups fight on when the instigator breaks off; a new
  instigator waits until they are done. Outcomes are reported per attacker, as in B-c.
- **Events:** `tale.confront.started` carries `<npc>` for the instigator and `<npc>:backup` for
  a groupmate.
- **Script part 4:** `test.tale.provoke backed:` picks a fighting-role NPC with a groupmate
  ready within 20 m (measured: in the test world a drifter and a hustler of one gang stand
  0-2 m apart; the "alone" filter, which exists for the punch, is skipped since part 4 does not
  punch). Parts 1-3 now pick NPCs with **no** groupmate within 30 m, so they keep testing a
  fight of one. 8 of 8 under load; mutation: no call for backup - part 4 fails.
- **T4 (the racket) is split to KAR-548:** nothing in the data names the player as the target
  of `offer_protection`/`threaten_harder` today; it needs a design addendum first.

### 3.5 As built: T4 - the racket (KAR-548, 2026-12-07)

- **As designed in §2.8/§2.9**, with these measured corrections:
  - **The "may an NPC start talking" guard** is *no conversation and no scripted scene*
    (`Narration.MayStartTalking`), not `NarrationManager.IsIdle()`: measured, the shipped game
    keeps a narration running all the time, and with `IsIdle` no walk-up (nor T2) ever fired. A
    narration may be interrupted, as "E to talk" does; a conversation may not.
  - **The start city has no criminal group** (measured: cluster 0's 10 groups are 8 `social`,
    2 `trade`, mean wealth 0.43-0.73) - so in the shipped start city the racket does not happen.
    Filed as KAR-549 for the owner. The game script makes one fighter's group criminal as declared
    test state (`test.tale.nearGang make`, logged as a warning).
    *Resolved by KAR-549:* the cause was the scenario draw (cluster 0 always gets `medium/0`, one of
    3 of 13 bakes that ended gang-free); since then every bake ends with a criminal group.
  - **Gang membership is decided at runtime and differs between runs** (measured in CI: the
    drifter/hustler pair that shares a group locally sat in groups 6 and 3 there, and no fighter
    had a ready groupmate within 20 m). So `tale-confront` part 4 uses `provoke backed:make`: if
    no real pair stands near, the nearest ready NPC joins the fighter's group
    (`TaleManager.MoveNpcToGroup`, declared test state, logged); part 4 then expects two ends of
    any reason (a backup may lose sight). Forced through that path 3 of 3, normal 5 of 5 under load.
- **Built:** `RacketRules`/`RacketStatus`/`RacketBook` (`Racket.cs`), `StampPlayerFact`,
  `GetGroupRacket`, `targetDayFact` on player interactions, `protection` / `refused_protection`,
  `protection` a payment; `TaleConversationStarter` (shared by the stander, the walker and the
  walk-up); the `walkup` part (`WalkUpStrategyPart`, `WalkUpBehavior`, `IWalkUpPurpose`,
  `RacketOfferPurpose`) with its plumbing (`_interrupting`); the driver with `ApproachChooser`
  (grudge > racket fight > offer); `tale.racket`; `props.npc.group_racket`; `tale.paid`; the
  stale session cleared after load; `expectNo` in `ScriptRunner`; verbs `test.player.setCash`,
  `test.tale.nearGang`.
- **Tests:** `RacketTests` (status with R3, stamps, paying, refusing, the enforcer rule, the
  book), `RacketDriverAndScriptTests` (priority, the fighter first, the script and its
  choices), `ScriptRunnerTests` (+`expectNo`), the conversation-start pins moved to the starter;
  `tale-racket.json` (CI lane A): a walk-up, "Get lost." and the enforcer, then another gang paid
  and left alone - 6 of 6 under load. Mutation: the refusal without its day stamp - no enforcer,
  part 1 fails. Part 2's `expectNo` is a smoke check (a gang that never refused would not fight
  anyway); that a payment protects is pinned in xUnit.

## 4. Save and cost

- Nothing new is saved: a confrontation is transient (after a load the NPC is in its ordinary
  state); its outcome lives in TALE properties, facts and trust, which are saved; health and cash
  are in `GameState`. The confrontation cooldowns are in memory - after a load an NPC may confront again at
  once, which is acceptable.
- The T2 rule runs once a second over materialised NPCs within 15 m - a handful.
- The model bake grows by one clip per collection (measured in B-b); the scenario bake is
  unchanged.

## 5. Decisions (owner)

**Decided (owner, 2026-12-06): D1-D6 as recommended.**

- **D1 - losing.** Recommended: knocked out, get up where you fell with 300 health, the attacker
  takes 20 % of your cash. Alternatives: wake up at home; reload the last save (game over).
  - *Changed by KAR-591 (owner D7, TALE-FIGHT-STRATEGIES.md §9.2):* the player gets up at the last
    polytope they rested at, with 1000 health; where they fell with 300 only if they never rested or
    that rest point no longer exists. The mugging stays.
- **D2 - animation.** Recommended: `Punch_RightHand` for every NPC model (backup fighters can be
  anyone). Alternative: only the models curated for fighting roles.
- **D3 - who fights back.** Recommended: drifter and hustler fight (T1, T2), everyone else flees
  as today; backup (T3) from any member of a group at odds with the player; fear ceiling 0.5; one
  instigator and two backups; 2 game hours between grudges - tuned with B-a's measurement.
- **D4 - damage.** Recommended: 100 per hit (ten hits); NPCs cannot hurt the ship.
- **D5 - self-defence.** Recommended: a punch at an attacker is `defend_self`, not `assault` - no
  new grudge, witnesses do not hold it against the player.
- **D6 - order.** Recommended: B-a…c first (one NPC, a fight with an outcome), then B-d (gangs,
  the racket), then S5.

## 6. Verification

- **xUnit:** `ConfrontationRules` (T1-T3 and each "not now"; the arithmetic of §2.1 as a test: a
  worker never fights, a drifter flees at the second punch), the hit-test geometry, the knockout
  rule, the outcome interactions (deltas, cooldowns, witnesses), the hearsay table, "every
  animation pack has a strike clip", the event names.
- **Game scripts in CI** (§2.7, `tale-confront.json`), each part mutation-checked: no damage
  applied → part 1 fails; `defend_self` reported as `assault` (or counted twice) → part 2 fails
  (it asserts two `tale.confront.hit`, then `tale.confront.ended …:fled`; the script punches at
  `tale.confront.started` without delay - with 300 health after part 1, three strikes would end it
  in a knockout first); no break-off on boarding → part 3 fails.
- **The hearsay is pinned in xUnit, not in the game script** (round 5): its network pass runs at
  game-hour boundaries (one per 75 real seconds) and passes a fact with chance 0.8, and the
  groupmate's conversation script must be one with the branch. So: an attacker at trust 0 with
  `player_fact.lost_to_player` → `PlayerGossip.Tell` gives its close tie `fights_back`; and a JSON
  scan of `tale.generic.json` and `tale.tag.routine.json` (the two scripts with the branch) checks
  the new gates sit before `group_warm`/`group_cold`. Talking to a groupmate of a beaten attacker
  is part of the owner's check. The job's
  time measured with the two lanes, under 5 min.
- **Bake:** the scenario bake byte-identical; the model bake's new clip frames measured.
- **Owner's check in the windowed game:** a hustler hit back; the punch reads as a punch; losing
  and winning feel fair; the fleeing attacker runs away from you.

## 7. Risks

- **Tuning:** T1 fires reliably by design; T2 and T3 depend on how often the player meets a
  grudge-holder or a gang - B-a measures before the numbers are fixed.
- **Walking through walls:** the straight-line approach checks line of sight and breaks off
  instead of crossing a building.
- **Resting bodies (KAR-536/538):** both directions of a hit are logical tests; nothing in the
  fight depends on a resting body's sensor contact.
- **Two systems in one fight:** flee/recover and `confront` share `TaleEntityStrategy`'s
  transitions (§2.2); `_onHitEvent` is the one place that decides between them.
- **Bake churn:** 13 of the 14 animation collections re-bake once (B-b); Android needs its two
  builds.

## 8. Not in S4b

- NPC weapons beyond fists, kicks, an NPC hand collider (`NpcMelee` stays unused).
- Authority (police) breaking up fights or arresting the player.
- NPC health and death from the player's punches (fear decides, as today). Both came later:
  fight health in KAR-587, and death in KAR-611 (losing a fight or being run over kills).
- Fights between NPCs as a visible scene (the DES resolves them abstractly).
- A player-facing standing display (roadmap §7).

## 9. Docs to update along the way

- `docs/tale/docs/ARCHITECTURE.md` (the NPC in the game: the `confront` part),
  `docs/tale/docs/REFERENCE.md` (the new interactions and events),
  the roadmap's S4b section (as built), `docs/testing/docs/EXPECT_IMPLEMENTATION.md` (verbs,
  events), CLAUDE.md only if a rule is learned.

## 10. Review record

- **Round 1 (Fable, 2026-12-06): YELLOW.** Worked in:
  1. *The T1 rule could not fire from player actions* (every act raises fear more than anger;
     `assault`'s cooldown with `repeatScale` 0) → §2.1 rebuilt on temperament (`onAssault` per
     role), the arithmetic printed, T2 without an anger threshold, a measurement and a named
     fallback.
  2. *The player's punch on a standing attacker depends on a resting body's contact* → a logical
     hit test in both directions (§2.4).
  3. *Witness facts do not travel by themselves* → the `PlayerGossip` table, `HeardFacts` and
     greetings in B-c (§2.6).
  4. *Nothing ticks a strategy; capture/resume/hit logic know four parts* → the driver in
     `_onSocialFrame`, `ConfrontEventPath`, the plumbing of §2.2, `DefendSelf` with cooldown 0.
  5. *One-shot playback, no citizen punch clip name* → §2.3.
  6. *Bake cost understated* → all 12 `ac-` collections, SSBO, Wuka (§2.3, §7).
  7. *Behaviour plumbing (collision dispatch, prompt, `OnExit` on purge)* → §2.2.
  8. *§1 slips (body shape, `PlayerCode`, passenger height)* → corrected.
  9. *A fleeing attacker may run toward the player* → flee away from the player (B-c).
  10. *Tests: arrive by moving, the scripts in the CI list* → §2.7.
- **Round 2 (Fable, 2026-12-06): YELLOW** - rounds-1 responses verified against the code; the
  role field is bake-safe (Chushi and TestRunner build their `RoleRegistry` in code). Worked in:
  1. *A punch counted twice* (contact and logical test, cooldown 0) → in `confront` router Hits
     with `PlayerCode` are ignored (§2.4).
  2. *"The hand is armed" has no observable* → `WalkController` publishes `player.punch` (§2.4).
  3. *CI budget* → one script for the fights, two lanes in the CI runner, backup script only if
     the budget holds; the break-off timer counts from the last strike (§2.2, §2.7).
  4. *14 collections, not 12* → 13 re-bake, `locomotion_hardday` included (§2.3).
  5. *Greeting gate and bystander trust* → own gates for the new tags, no trust write at delta 0
     (§2.6).
  6. *T3 fires after the first punch for any grouped victim* → stated as intended, capped (§2.1).
  7. *Knockout in the ship* → §2.5.
  8. *Driver details* → §2.1.
  9. *Field name `PunchRightAnim`* → §2.3.
- **Round 3 (Fable, 2026-12-06): YELLOW** - round-2 responses verified (the hook, the ignore, the
  lanes are collision-free, 13 of 14, the driver, the ship). Worked in:
  1. *The new hearsay could never fire* (bystanders without trust never tell) → the attacker
     carries the facts and tells them; witness facts stay local; gates before `heard_hurt` (§2.6).
  2. *"Exactly two punches" not pinned* → `test.tale.provoke` sets fear 0.15 and skips earlier
     attackers; fear range 0.10-0.20 stated (§2.1, §2.7).
  3. *The ignore must come before the report* → §2.4.
  4. *The drifter's second punch* is self-defence, not a second assault → §2.1.
  5. *§7 said 12* → 13 of 14.
  6. *Lanes: wait and exit codes, timeouts under contention* → §2.7.
  7. *The driver runs every frame* → its own one-second throttle (§2.1).
  8. *Zero-delta skip details* → `Applied` stays true; bystanders with a fact are saved (§2.6).
  9. *Health 0 from the physics callback* → detected on the logical thread, one place (§2.5).
- **Round 4 (Fable, 2026-12-06): YELLOW** - round-3 responses verified (the attacker tells,
  facts on the victim of a player-only type, `heard_<tag>` published for every `HeardFacts` entry,
  0.15 → 0.40 → 0.65, the zero-delta skip, the lanes). Worked in:
  1. *Groupmates land in `group_cold`* → the new gates before `group_warm`/`group_cold` (§2.6).
  2. *"Two punches" had no observable* → `tale.confront.hit` for a landed punch; event names in a
     scanned class (§2.7, §6).
  3. *Part 1's fear not pinned* → `test.tale.approach` pins it for fighting roles (§2.7).
  4. *Health is lowered on the logical thread already* → §2.5 corrected.
  5. *`cashPaid` and `PlayerAction` values* → B-c.
  6. *Cooldown scope* → every end stamps it (§2.1).
  7. *Which D4* → the headless plan's (§2.7).
- **Round 5 (Fable, 2026-12-06): GREEN** - buildable as written; round-4 responses verified
  (the branch exists in exactly `tale.generic` and `tale.tag.routine`; a groupmate reaches the new
  gates; `ConfrontEvents` linkable as its own file; no event name is a dot-prefix of another;
  cashPaid plumbing correctly scoped). Minor notes absorbed: the hearsay pinned in xUnit, the
  groupmate talk in the owner's check (§6); part 2 punches without delay (§6); "the confrontation
  cooldowns" (§4); two line references (§1).

- **Round 6 (Fable, 2026-12-06), on the §2.8 addendum: YELLOW.** Worked in:
  1. *The offer gate in the drifter role script is almost never reached* (tag scripts win;
     criminal groups are typed by means, not role) → the gate on `props.npc.group_type` in six
     scripts.
  2. *`tale.pay protection` is refused by code* → `PaymentInteractions` gains `protection`.
  3. *A `racket` event is dropped by the `HoldsGrudge` re-check* → its own branch.
  4. *Refusal → standing −0.5 is the best case* → trust set to 0, backup "likely, not certain".
  5. *The test verbs do not exist* → `gang:` selector and a `tale.paid` event.
  6. *Day stamps must mark contact* → `StampPlayerFact`.
  7. *Hearsay and greeting* → no hearsay in T4, a paid-up greeting.
  8. *Enforcement rate over 7 days* → one per group per game day (R4).
  9. *Regrouping, unmaterialised members* → stated. 10. *Save* → via deviations. 11. *Driver
     cost* → status cached per tick.

- **Round 7 (Fable, 2026-12-07), on §2.9: YELLOW.** Worked in: 1. *`MayConverse` stays true during
  a conversation; a new one replaces it* → `Session == null && IsIdle()`, checked twice. 2. *The
  watcher's end callback is owner-specific* → `Start` returns it. 3. *Three routine scripts have no
  branching entry* → no gate there; the offer walks up again while refused. 4. *`tale.racket` must
  be registered* → `nogame.narration.json`. 5. *Nothing marks a running walk-up* →
  `RacketBook.WalkingUp`. 6. *Strategy plumbing* → listed. 7. *Who ends the dialogue* → the part,
  12 m / ship / purge; no `Confrontations.End`. 8. *Driver priority* → grudge > racket > offer.
  9. *`quiet` verb* → `expectNo` step; events renamed `tale.walkup.*`. 10. *Session survives a
  load* → cleared after load. 11. *Quest, purpose* → stated; `IWalkUpPurpose`.

- **Round 8 (Fable, 2026-12-07), re-review of §2.9: YELLOW** - round 7 verified resolved. Worked
  in: 1. *A failed walk-up retries every second* → stamped on start. 2. *Order on a refused day* →
  stated. 3. *`group_racket` injection* → `InjectNpcProps`, `_injectedKeys`, at talking time, an
  `else`. 4. *Wrong load test* → an xUnit parse of `tale.racket`. 5. *`expectNo` plumbing* →
  stated, not counted as an expect. 6. *The offerer's fear* → pinned by `nearGang`.

- **Round 9 (Fable, 2026-12-07), final check of §2.9: GREEN** - round 8 verified resolved; nothing new.
