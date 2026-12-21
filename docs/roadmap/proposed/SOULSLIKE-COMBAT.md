# Soulslike combat on foot — proposal

**Status:** Folded into [TALE-FIGHT-STRATEGIES.md](../../tale/plans/proposed/TALE-FIGHT-STRATEGIES.md)
(2026-12-16), which stages it and records the owner's direction. Read that first. **§2.2's
recommended will-to-fight bar is NOT the plan:** NPCs get real fight health there.
This note stays as the survey and the option detail.
· **Written:** 2026-12-07 · **Depends on:** TALE S4b ([TALE-S4B-CONFRONTATION.md](../../tale/plans/proposed/TALE-S4B-CONFRONTATION.md)),
including T4 the racket (KAR-548, merged). Line references are from `feat/kar-548-racket` at
`36b73a41`; they were spot-checked against master on 2026-12-16.

The owner wonders whether fights on foot should get a soulslike control system: stamina and health
for the player, a health indicator over the NPCs fighting the player, estus-like flasks (perhaps fed
by the collected cyan cubes), and the polytopes as a kind of bonfire. This note surveys what exists
once S4b is in, what each idea would touch, how the controls would change, and which decisions are
the owner's. Nothing here is decided.

## 1. What exists after S4b (survey)

**Attack.** The walking player punches on `<fire>`, alternating right and left hand
(`WalkController.cs:420-462`), and publishes `player.punch`; each `ConfrontBehavior` judges it
logically (attacker within 1.6 m, ±60° in front). Outside a fight the armed hand collider still
reports contact Hits through `CitizenCollisionRouter`.

**Input gaps.** `<fire>` is hard-wired to mouse button 0 in `InputController._codeToMouseButton`
(`InputController.cs:556-573`) and is **not** in `models/nogame.bindings.json`, so it cannot be
rebound and **has no gamepad button at all**. `rmb`/`mmb` are emitted and used by nothing. On
touch, `WalkTouchButton` pushes `<fire>`. Gamepad today: A jump, B free, X change, Y interact,
LB run, RB free, triggers accelerate/brake (meaningful only in the ship), right-stick click zoom.

**NPC strike.** `ConfrontationRules` (`JoyceCode/engine/tale/Confrontation.cs`): strike range
1.3 m, `StrikeContactSeconds` 0.1 s after the clip starts, `StrikeInterval` 1.2 s, 100 damage.
A 0.1 s wind-up cannot be read, dodged or parried by a human.

**Player health.** `GameState.Health` (0..1000, saved). Lowered by NPC strikes (100) and vehicle
contacts (2-17, `DriveCarCollisionsController._decreaseHealth`). At 0 `KnockoutModule` fades for
3 s, the player gets up **where they fell** with 300, on foot the instigator takes 20 % of the cash
(owner decision S4b D1). Shown as a plain number (`Scores.cs`, `_eHealthDisplay`).

**NPC "health".** None. Fear decides: a landed punch is `defend_self`, fear +0.25, above
`FearCeiling` 0.5 the attacker flees. S4b §8 excludes NPC health and death on purpose.

**Polytopes.** `GeneratePolytopeOperator`: at most one per fragment, on a random estate without
buildings, seeded (`RandomSource(_myKey)`), stand static, ball dynamic and consumable. Touching the
ball (on foot or by ship) sets `Health = 1000`, `NumberPolytopes++` and lets the ball vanish
(`DriveCarCollisionsController._onPolytopeCollision`). Nothing remembers a consumed ball: it is back
after the fragment reloads. `NumberPolytopes` is counted and shown, never spent.

**Cyan cubes.** `GenerateCharacterOperator` (cubes) places about 2 per 5 street points per fragment;
they come back on fragment reload. Collected on foot and by ship; `NumberCubes++`, never spent,
not shown.

**HUD building blocks.** `OSDText` has `GaugeValue` (0..4095) and `GaugeColor`; the speed display
already uses it as a bar. `OSDText` on a world entity is how polytopes get their labels — the same
works over an NPC's head.

**Animation clips on disk** (`models/models/people/polyperfect/`, shared by all rigs):
`Punch_LeftHand`, `Punch_RightHand`, `Kick_LeftFoot`, `Walk_Left`, `Walk_Male`,
`Walk_InPlace_Female`, `Run_InPlace`, `Running_Jump`, `Standing_Jump`, `Idle_*` (4),
`Death_FallForwards`, `Death_Slashed`, `Death_Stabbed`. **Missing for this proposal:** roll/dodge,
block, drink, hit reaction (stagger). See §6.

## 2. The ideas, one by one

### 2.1 Stamina (player)
- A transient value (not saved), e.g. 100, regenerating ~30/s after 0.6 s without spending.
- Costs: punch 15, dodge 25, run 10/s, block absorbs a hit for 20. At 0 the action is refused
  (run falls back to walk). *Changed (KAR-610, owner):* running costs nothing. This game
  deliberately differs from the souls convention here.
- **Touches:** `WalkController` (run at 22 km/h, `_isFireTriggered`, a new dodge), a small
  `PlayerStamina` service or module, HUD.
- **Tests:** `test.player.punch` and the fight scripts (`tale-confront` part 2 expects exactly two
  punches before the flee) must not become stamina-dependent: either the verbs refill stamina or
  the budget always covers three punches.

### 2.2 Health bars
- **Player:** replace the number in `Scores.cs` with a gauge (`OSDText.GaugeValue`), stamina bar
  below it. Cheap, no decisions needed.
- **NPC — owner decision (§5 Q2).** Real HP for TALE NPCs contradicts S4b §8 and drags in NPC
  knockout/death, persistence and society consequences. Recommended instead: a **"will to fight"
  bar** = how far the attacker's fear is from `FearCeiling` (full at the fear it entered the fight
  with, empty at 0.5 = it flees). It reads like a boss bar while TALE stays the truth.
- **Touches:** `ConfrontBehavior` (owns the attacker; sets/clears an `OSDText` on its entity in
  `OnEnter`/`OnExit`), with up to three attackers at once (instigator + two backups, B-d).

### 2.3 Flasks from cubes
- `GameState.FlaskCharges` and `FlaskMax` (saved). A new action **drink**: heals e.g. 400 over
  1 s, cannot be used while striking, interruptible by a hit.
- **Owner decision (§5 Q4)** — what cubes are for:
  - (a) **cubes raise the maximum**: every N cubes (e.g. 100) one more charge, up to e.g. 5;
    charges refill only at a polytope. Recommended: cubes are plentiful and farmable by ship, so
    as a direct currency they would make flasks endless.
  - (b) cubes *are* the refill: N cubes buy one charge anywhere.
- **Touches:** `GameState` (+`Fix()`), `DriveCarCollisionsController._onCubeCollision` (or a
  listener on it), `WalkController` (the drink state), bindings, HUD, a drink clip (§6).

### 2.4 Polytopes as bonfires
- **Rest by intent, not by touch:** walking near a polytope shows "E to rest" (as "E to talk");
  resting heals to 1000, refills flasks, and records the polytope as the **last rest point**.
  The ship no longer consumes polytopes (or keeps a plain heal, owner's choice).
- **Stable identity:** placement is seeded per cluster and fragment, so
  `(cluster IdString, fragment index)` is a stable name — persist that, never a registration
  order (convention: stable ids for saves). A world regeneration (`DbVersion` bump) moves
  polytopes; then the saved rest point is invalid and the fallback is "where you fell".
- **Owner decision (§5 Q1) — collides with S4b D1:** a knockout could wake the player at the last
  rest point instead of where they fell. The mugging (20 % cash) can stay either way.
- **Not** "enemies respawn on rest": TALE state is never reset by a rest. At most a rest could clear
  in-memory confrontation/racket cooldowns — probably not even that.
- **Touches:** `GeneratePolytopeOperator`, `PolytopeVanishBehaviour` (the ball stays), the
  polytope handlers in `DriveCarCollisionsController`/`WalkBehavior`, `KnockoutModule`,
  `GameState` (`LastRestPoint`), an interaction prompt, `NumberPolytopes` (rests counted? or
  retired).

### 2.5 Dodge, block/parry, readable strikes
- **Wind-up:** `StrikeContactSeconds` 0.1 → about 0.4-0.6 s with a visible tell (the clip slowed
  or held at its wind-up frame). Without this, dodge and parry are pointless.
- **Dodge:** a short dash (≈3 m, 0.4 s) with invulnerability frames during which
  `ConfrontationRules.StrikeLands` fails. **Block:** held; a hit costs stamina instead of health.
  **Parry** (optional): block pressed within ~0.2 s before contact staggers the attacker and adds
  extra fear.
- **Touches:** `WalkController`, `ConfrontationRules`/`ConfrontBehavior` (timing, invulnerability,
  parry), `tale-confront.json` and `tale-racket.json` timing (the knockout in part 1 takes longer),
  `AnimationPackCompletenessTests` if new clips become mandatory.

### 2.6 Lock-on
- A camera mode in `FollowCameraController` aiming between player and target; `WalkController`
  moves relative to the target (strafe — `Walk_Left` exists, mirrored for right). Target switch by
  stick flick/mouse wheel. With backup there are up to three attackers, so it matters.

## 3. Controls

| Action | Mouse/keyboard | Gamepad | Touch |
|---|---|---|---|
| Attack | LMB (today) | **none today** → RB | fire button (today) |
| Dodge | Space is jump: overload on foot in a fight, or a new key (e.g. Left Alt) | B | new button |
| Block/parry | RMB (unused today) | LB is run → LT on foot | new button |
| Drink | R (new) | X is "change" → D-pad up? (cursor keys in menus) | new button |
| Lock-on | MMB / Middle mouse | right-stick click (zoom today) | tap the target |
| Rest | E (interact) | Y (interact) | interact |

- **`<fire>` moves into `nogame.bindings.json`** as an action (`attack`) so it can be rebound and
  given a gamepad button. Needed regardless of everything else.
- On foot the triggers are free (they drive the ship); bindings are per action, so on-foot actions
  may share them.
- Touch gets crowded (4-5 buttons). Every on-screen button pushes
  `INPUT_ACTION_PRESSED`/`_RELEASED`, never a fake key (CLAUDE.md input rule).

## 4. Work packages (suggested order)

1. **C-a, no decisions needed:** `attack` action in the bindings with a gamepad button; player
   health and stamina bars as gauges; will-to-fight bars over attackers (if §5 Q2 goes that way).
2. **C-b stamina:** the budget, costs, regeneration, test verbs unaffected.
3. **C-c rest and flasks:** polytope rest point, flasks, cube rule, knockout wake-up per §5 Q1.
   Save: new `GameState` fields only (no `DbVersion` bump needed: missing fields take defaults).
4. **C-d readable fights:** wind-up, dodge, block/parry, lock-on — needs clips (§6) and retuning
   S4b's numbers and CI scripts.

**Start only after KAR-548 is merged:** all packages touch `WalkController`, `ConfrontBehavior`,
`Confrontation.cs` and `KnockoutModule`, which are in flight there.

## 5. Owner decisions

1. **Losing:** keep S4b D1 (get up where you fell), or wake at the last rested polytope?
2. **NPC bar:** real HP for TALE NPCs, or the recommended will-to-fight bar (fear)?
3. **Pace:** slower, readable strikes with dodge/block/parry — this retunes S4b and its scripts.
4. **Cubes:** (a) raise the flask maximum (recommended), or (b) buy refills?
5. **Clips:** where roll, block, drink and hit-reaction animations come from (§6).

## 6. Animation clips

Needed: roll/dodge, block (loop), drink, hit reaction. Options:
- **Buy/extend from the same source** (the Polyperfect people pack the current clips come from, or
  a compatible library) — same rig, so they drop into the existing `full`/`locomotion` packs.
- **Retarget from a library** (e.g. Mixamo) onto the Polyperfect skeleton — work per clip,
  bone order is contract (`AnimationBatch.FrameNos`, baked clips alphabetical).
- **Hand-keyed simple clips by script** — a block pose, a drink (raise arm, tilt head) and a short
  stagger are a handful of keyframes on a few bones and could be generated programmatically
  (e.g. Blender's Python API, not installed on this machine). A convincing roll is not realistic
  that way.
- **Stopgaps without clips:** dodge as a dash in the run pose, block as `Idle` with the arm bone
  held, hit reaction as the existing 0.4 s stagger push.

Every new clip re-bakes the animation collections it joins (S4b B-b measured +7 % for one clip in
13 packs) and needs Wuka's two builds.

## 7. Not in this proposal

- Weapons beyond fists and kicks; fights between NPCs as a visible scene. (NPC death came with
  KAR-611: losing a fight or being run over kills.)
- Difficulty settings, levelling, souls-like currency loss on death (the mugging already plays
  that role).
