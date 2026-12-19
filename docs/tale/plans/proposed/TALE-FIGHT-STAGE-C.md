# On-foot combat, stage C — readable combat (plan)

> Follows [TALE-FIGHT-STRATEGIES.md](TALE-FIGHT-STRATEGIES.md) §9.4 (stages A and B, done under
> epic KAR-584). Option detail and the controls survey are in
> [SOULSLIKE-COMBAT.md](../../../roadmap/proposed/SOULSLIKE-COMBAT.md) §2.5, §2.6, §3, §6.
> **Status:** proposed, owner asked to lay it out and start (2026-12-18); epic KAR-599. Reviewed
> 2026-12-18 (Fable, YELLOW: controls, the hit-test seam, the test timing and the script list),
> all findings folded in. **Built:** C1 (KAR-600, #317), C2 (KAR-601, #318), C3 (KAR-602, #319, guard pose KAR-608 #320), C4 (KAR-603) · **Written:** 2026-12-18 ·
> Line references are from `origin/master` at `76b8ad83`.

## 0. Why

Stages A and B gave the fight its soulslike *logic*: health, stamina, flasks, rest points and a
respawn with a reason. A fight still *plays* like trading punches. The NPC's strike lands 0.1 s
after it starts (`ConfrontationRules.StrikeContactSeconds`,
`JoyceCode/engine/tale/Confrontation.cs:51`), so the player cannot see it coming and can do nothing
about it but walk away. Readable combat means the player can read a strike and answer it:

- **a visible wind-up** before every NPC strike;
- **a dodge** with a moment of invulnerability;
- **block and parry**;
- **lock-on**, because with backup there are up to three attackers.

Without the wind-up, dodge and parry are pointless, so it comes first.

## 1. What exists (measured, not assumed)

- **The NPC strike** (`nogameCode/nogame/characters/citizen/ConfrontBehavior.cs:83-128`): it takes
  an attack token, plays `Punch_RightHand` once from frame 15, tests the hit 0.1 s in
  (`StrikeLands`: 1.6 m, ±60°), and ends after 0.5 s. The next strike comes 1.2 s after the last
  started. A hit costs 100 of the player's 1000.
  - Frames 0-14 of the clip are never shown: both the NPC and the player start at 15
    (`WalkController.cs:499`).
  - A player punch that lands during a strike breaks it off (`OnStruck`, `:37-42`) and staggers
    the NPC for 0.4 s (`AFightBehavior._onPlayerPunch`).
- **Animation playback** (`JoyceCode/engine/joyce/systems/AnimationSystem.cs:28-77`): every clip
  advances at 60 frames per second; a one-shot clip stops at its last frame. Nothing can hold a
  clip at a frame or play it slower.
- **Clips on disk** (`models/models/people/polyperfect/`): idle (generic, hard day, texting,
  waving), walk (male, female, **`Walk_Left`**), run, standing and running jump, punch left and
  right, **`Kick_LeftFoot`**, and three deaths. There is **no** roll, block, drink, hit-reaction or
  strafe-right clip. NPC packs carry idle, run, walk, the right punch and a death; the player's
  `full` pack adds the jumps and the left punch (`models/nogame.animations.json`).
- **Stamina** (`nogameCode/nogame/modules/fight/StaminaBudget.cs`, KAR-592): 100, regenerating
  30/s after 0.6 s without spending; a punch costs 15; refused only at 0. Running costs nothing
  (KAR-610, owner; KAR-592 had it spend 10/s).
- **Controls** (`models/nogame.bindings.json`): attack is LMB / RB, run Left Shift / LB, jump
  Space / A, drink R / B, interact E / Y, change (get in and out) F / X. The right stick, pressed,
  zooms. RMB and MMB are free. The triggers are bound to `brake` and `accelerate` (axes, with a
  range modifier) and only unread on foot. A control belongs to one action only
  (`BindingTable._mapControlToAction`, `JoyceCode/builtin/controllers/bindings/BindingTable.cs:43`).
- **The camera** (`JoyceCode/builtin/controllers/FollowCameraController.cs`) follows the player's
  orientation and movement, with mouse and stick offsets. It has no target mode, but a mode-request
  event (`EventTypeRequestMode`, `:81`) that a target mode extends.

## 2. Design

### 2.1 The wind-up (C1)

- An NPC strike gets three phases:
  - **wind-up, 0.5 s:** the punch clip's frames 0-15 played slowly across it (the arm draws back),
    then held. This is the tell;
  - **strike:** the clip from frame 15 at normal speed; the hit is tested 0.1 s in, as today;
  - **recovery:** back to idle, 0.4 s after the hit test.
- The next strike comes **1.8 s** after the last one started (1.2 s today). Ten strikes on a
  player who does nothing take about 18 s instead of 12 s.
- **The wind-up can be punished:** a player punch that lands during it breaks the strike off and
  staggers the NPC (today's rule, which now has a window worth aiming for).
- **New event** `tale.confront.windup` (code: the NPC id) at the start of the wind-up. The
  existing `tale.confront.strike` moves to the moment the arm comes forward, so the game scripts
  that wait for it keep their meaning.
- **Engine:** `AnimationState` gets a *held* flag. While it is set, `AnimationSystem` does not
  advance the frame, and the behaviour sets the frame itself. That is all the wind-up needs, and
  the block pose and the stopgaps below use it too.

### 2.2 The dodge (C2)

- **Control (recommended): tap run.** Tapping Left Shift / LB (released within 0.25 s) dodges;
  holding it runs, as today. This is the souls convention, and it needs no new key or button.
- **What it does:**
  - a dash of 3 m over 0.4 s in the direction the player is steering, or straight back when not
    steering;
  - **invulnerable for the first 0.3 s:** an NPC strike whose hit test falls in it misses, and
    `tale.confront.dodged` is pushed;
  - costs 20 stamina; refused at 0, like a punch (being winded did not refuse it; KAR-610
    removed the winded state together with the run cost);
  - no punch, drink or second dodge until it ends. It never runs off a ledge (the walk's own
    collision and floor rules apply to the dash).
- **Stopgap look:** the `Running_Jump` clip (already in the player's pack) over the dash.
- **Tap or hold:** run starts at press today and spends from the first frame
  (`WalkController.cs:383-384, 966`). C2 adds a hold timer: run starts once the button is held
  0.25 s, and a release before that dodges.
- **Direction under lock-on:** the dash goes where the walk steers, so once C4 makes steering
  relative to the target, the dodge follows without a rule of its own.
- **As built (KAR-601):** the hold timer is in, as planned - run starts after 0.25 s held
  (`RunTap`); not yet judged by playing it. A strike that misses a player in the middle of a dash
  counts as dodged too (out of reach), not only one inside the invulnerable 0.3 s. A steered dash
  faces where it goes; a dash straight back keeps the player's facing. A dodge cuts a punch's
  recovery short. Refused while drinking, in the air or knocked out. `tale-confront` dodges one
  strike, timed against its wind-up (`test.player.dodge strike`), and checks the dash went 2-3.2 m.

### 2.3 Block and parry (C3)

- **Control (recommended):** hold RMB / LT. RMB is a binding (`block`). LT is not rebound: a
  control belongs to one action, and LT is `brake`. `WalkController` reads the left trigger above
  half travel as block on foot, as it already reads the sticks.
- **Block:**
  - while held, the player walks at half speed, cannot run or punch, and stamina does not
    regenerate;
  - a strike that lands from within ±70° of the player's facing costs **25 stamina and no
    health** (`tale.confront.blocked`);
  - **guard break:** at 0 stamina the strike lands in full and the player flinches.
- **Parry:**
  - a block started within **0.2 s before** the strike's hit test parries it: no stamina cost, and
    the attacker staggers for **1.2 s** (0.4 s for an ordinary landed punch), with
    `tale.confront.parried`;
  - **riposte:** the player's next punch that lands during that stagger does double damage (200).
- **Who is staggered:** a parry staggers the one attacker it answered. A second attacker holding
  the other attack token (`FightEncounter.AttackTokens` = 2) keeps striking, so a riposte never
  locks the player in place.
- **Flinch:** a strike that lands (not blocked, not dodged) stops the player for 0.3 s: no punch,
  dodge or block. A drink is already interrupted (`KnockoutModule.NoteHit`).
- **Stopgap look:** the guard is the player's `Punch_LeftHand` clip held at its raised-fist frame.
  The frame is chosen by looking at it in the game, not guessed.
- **As built (KAR-602):**
  - RMB is the `block` binding; the left trigger stays `brake` and is read on foot through
    `HeldTrigger` (held above 127 of 255, let go below 96, so it does not flicker at the threshold).
  - **Only a fresh press parries.** A block held through a dodge, a drink or a flinch comes back
    as an old block (`BlockGuard.ResumedFor`, past the window). Otherwise holding block through a
    flinch would parry the next strike for free.
  - **Behind the guard the player keeps their facing** while walking (the guard covers ±70° of
    it). Otherwise backing away would turn the guard away from the attacker. Lock-on (C4) will
    decide the facing instead.
  - A block with less than 25 stamina left still holds and drops stamina to 0; the next one breaks
    (the rule for punches and dodges). No drink starts from behind the guard.
  - **The guard frame was chosen by looking (KAR-608).** It is frame 5 of `Punch_RightHand`, not
    `Punch_LeftHand` as planned. Rendered frames (`tools/render-clip-sheet.py`, Blender headless)
    show the right punch opening with a boxing guard: both fists up before the chin, steady over
    frames 0-12. The left punch's opening is lopsided: one fist at the chin, the other hand open by
    the chest. KAR-602 first held the left punch at frame 14, picked from its motion.
    ![Guard candidates](img/KAR-608-guard-candidates.png)
  - **Found while rendering, for C1 and C6:** the right punch's frames 0-12 are that steady guard,
    not a draw-back. The arm starts forward around 15 and is fully out around 21-24. So C1's
    wind-up (frames 0-15 scrubbed over 0.4 s) reads as "raises the fists and holds them", not as a
    fist drawn back. It is still a tell, but C6 should judge clips with a real wind-up. The render
    script is the tool for that.
  - `tale.confront.blocked`, `parried`, `guardBroken` and `riposte` (code `<npc>:<punch>`). A
    strike that lands, or breaks the guard, asks the player to flinch through
    `PlayerGuard.RequestFlinch`.
  - Test verb `test.player.block` (`on`, `off`, and `parry`, timed against the next wind-up). The
    game script `tale-guard` blocks four strikes, has the fifth break the guard, then parries and
    ripostes (500 to 300 fight health on the HUD).

### 2.4 Lock-on (C4)

- **Control (recommended):** MMB on the mouse (a `lockon` binding); on the gamepad a **click of the
  right stick without moving it** (pressing and moving it still zooms). The binding file cannot
  say "on release, if the stick did not move": `InputController` recognises that click and pushes
  `INPUT_ACTION_PRESSED` with `lockon`.
  - Pressing it locks on to the fight participant nearest the centre of view within 15 m.
  - Pressing it again moves to the next participant; after the last one it releases.
- **While locked:**
  - the camera looks at the point between the player and the target, and its yaw follows the line
    from the player to the target;
  - steering moves *relative to the target* (forward goes towards it, left and right circle it),
    and the player always faces the target, so punches go where the player is looking;
  - the fight HUD marks the target's bar.
- **It releases** when the target goes down, its fight ends, or it is more than 20 m away.
- **Stopgap look:** circling uses the walk clip. `Walk_Left` is on disk, but there is no
  mirrored right one, and the engine cannot mirror a clip.
- **As built (KAR-603):**
  - **Controls:** MMB is the `lockon` binding. A right-stick click is recognised by
    `builtin.controllers.StickClick`: pressed and released without the stick leaving 0.3 of its
    travel, so a press that zooms is no click. `InputController` pushes it as the `lockon` action.
  - **Who can be locked** are the NPCs with fight health left (`FightHealth` above 0, the HUD's
    fighters). The pure `nogame.modules.fight.LockOn` chooses and cycles:
    - each press in a round takes the best participant not yet locked in it, by angle from the
      view and then distance. After the last one the lock releases.
    - The order therefore does not depend on the camera having turned to the previous target.
      Ranking by angle alone would bounce between two participants and never release.
  - **While locked:** `WalkController` takes the line to the target as "front". Steering, the
    dodge's direction and the facing follow it, and the player faces the target even while
    blocking or dodging.
    - The camera reads the target from the static `builtin.controllers.CameraLockOn`, a point, so
      the engine's camera knows nothing of fights. Its yaw follows the line, and it looks 35 % of
      the way to the target.
    - The HUD shows the target's name in gold (`FightHudModule.MarkedNpcId`).
  - **Release:** when the target goes down (fight health 0), its fight ends, it is beyond 20 m, or
    the player leaves the walk (boards the ship).
    - The release can come a frame **before** `tale.confront.down`: health reaches 0 at the
      punch, the down event when the fight changes part. Scripts ask
      (`test.player.lockOn state`) rather than expect an order.
  - `player.lockOn` (code: the NPC id, or `off`) is pushed on every change.
  - **Not judged by eye yet:** the camera framing. The game scripts run headless.

### 2.4b How a strike asks the player (C2, C3)

- The NPC strike applies its damage inline today (`ConfrontBehavior._strike`). C2 adds a static
  `PlayerGuard` in `nogameCode/nogame/modules/fight/` (the pattern of `KnockoutModule.IsKnockedOut`)
  that `WalkController` keeps up to date: dodging since when, blocking since when.
- A pure `ConfrontationRules.StrikeOutcome(...)` turns that, the player's facing and the
  attacker's position into Hit, Dodged, Blocked, Parried or GuardBroken, and is unit-tested.
- A blocked, parried or dodged strike does not call `KnockoutModule.NoteHit`: that would interrupt
  a drink and record a knockout cause.

### 2.5 Touch (C5)

- Two new on-screen buttons on foot, dodge and block. Each pushes
  `INPUT_ACTION_PRESSED` / `_RELEASED` with its action, never a fake key (the input rule).
- Lock-on on touch is automatic: the first attacker of a fight is locked, and tapping another
  attacker switches to it. Five buttons do not fit.
- **As built (KAR-604):**
  - **Buttons** (`WalkTouchButton`): block left of attack, dodge below it. The icons are
    `models/osd/but_block.png` and `but_dodge.png`, packed into the emissive atlas the Android
    build already ships.
    - Block pushes the `block` action, the one the right mouse button is bound to.
    - Dodge pushes a new `dodge` action, and its press dodges. It is the touch twin of a tap on
      run: one button cannot both run when held and dodge when tapped. Its action ids live in the
      pure `nogame.modules.fight.CombatTouch`.
  - **Automatic lock** (`LockOn.Auto`, on touch only): `WalkController` locks the earliest
    participant within 15 m, in the order they appeared, which is the first attacker.
    - When it goes down, the next one still fighting is locked.
    - A backup joining straight ahead does not take the lock away.
  - **Tap to switch:** `WalkTouchButton` also watches fingers (`TouchTap`).
    - A tap is a finger lifted within 0.4 s, having moved no more than 0.03 of the screen.
    - It sits below `ClickModule` in the input pipeline, so a finger on a button never reaches
      it. It sits above `InputController` and only watches, so the sticks still get every finger.
    - `WalkController` projects each participant's chest (1.2 m up) through the main camera
      (`LockOn.ToScreen`, ClickableHandler's mapping) and locks the one nearest the tap. It must
      be within 0.1 screen heights (`LockOn.PickOnScreen`).
  - **Test verbs:**
    - `test.touchControls on` turns the touch controls on. Inject it before walk mode.
    - `test.touchButton <texture>:down|up` presses an on-screen button through its own click
      factory, so the event is the button's.
  - **Game script:** `tale-touch` (CI lane A) shows the lock goes on with no press. The block
    button's guard takes a strike, and the dodge button dodges.
  - **Not exercised end to end:** the tap that switches between two attackers. The game scripts
    have no fingers, so `CombatTouchTests` covers the tap, the pick and the projection.

### 2.6 Real clips (C6, after an owner decision)

C1-C5 are complete without new clips: every new action has a stopgap from clips that exist.
Real clips replace the stopgaps: roll, block loop, drink, hit reaction and strafe right. The options
are in SOULSLIKE §6:
- buy them from the same source (the Polyperfect pack), so they share the rig;
- retarget them from a library such as Mixamo, at work per clip;
- key simple ones by script (block, drink, a stagger).

Every new clip re-bakes the collections it joins (+7 % for one clip in 13 packs, S4b B-b) and
needs Wuka's two builds.

## 3. What changes for the player

- An NPC visibly draws back before it strikes. Watching it pays: step back, dodge through it,
  block, or punch it during the draw.
- Fights take longer and are fairer one on one. A group still wins against a player who only
  trades punches.
- Punches, dodges and blocks all spend stamina. With the numbers above, one on one the budget
  hardly binds: between two strikes the player regains (1.8 − 0.6) × 30 = 36, more than a dodge
  (20) or a block (25). Against two attackers it does. Whether in-fight regeneration should be
  lower is measured in C2, not decided here.

## 4. Owner decisions

The owner asked to lay out C and start (2026-12-18). The recommendations below are what is built
unless the owner says otherwise. C1 depends on none of them except its numbers.

- **E1. Pace** (SOULSLIKE §5 Q3): a 0.5 s wind-up, and strikes 1.8 s apart. *Recommended.*
- **E2. Dodge control:** tap run (*recommended*), or a key and button of its own.
- **E3. Block control:** RMB / LT (*recommended*).
- **E4. Lock-on control:** MMB / right-stick click without moving it (*recommended*), or a
  D-pad button.
- **E5. Parry and riposte:** both (*recommended*), parry only, or neither.
- **E6. Clip source** (SOULSLIKE §5 Q5): decide after C1-C5 are playable with stopgaps
  (*recommended*), or now.

## 5. Work packages → tickets

| WP | What | Depends on |
|---|---|---|
| **C1** (KAR-600) | Wind-up: held animation frames, strike phases, retuned interval, `windup` event, game scripts retimed | — |
| **C2** (KAR-601) | Dodge: tap run, dash, invulnerability, stamina, `dodged` event, test verb and game script | C1 |
| **C3** (KAR-602) | Block, parry, riposte, flinch, trigger as held button, test verbs and game script | C1 |
| **C4** (KAR-603) | Lock-on: camera target mode, movement relative to the target, HUD mark | — (useful after C1) |
| **C5** (KAR-604) | Touch: dodge and block buttons, automatic lock-on | C2, C3, C4 |
| **C6** (KAR-605) | Real clips replace the stopgaps | E6 |

Each package gets a game script in the style of `tale-confront`, expecting `dodged`, `blocked` or
`parried`, never a fixed wait. Reacting to `windup` with a verb does not test the timing: the hit
test comes 0.6 s later, after the dodge's 0.3 s of invulnerability, and a block started then is
never a parry. So the verbs are armed relative to the next hit test (`test.player.dodge` and
`test.player.block` take the lead time before it), and `dodged` is pushed for any strike that
misses during a dodge, whether by invulnerability or by distance.

## 6. Not in this plan

- NPCs that block or dodge the player's punches: a later `IFightTactic` (a `Guard` tactic),
  through the hook KAR-589 built.
- Heavy attacks, kicks as a second attack (`Kick_LeftFoot` exists), weapons, NPC death.
- Police arrest and wanted levels (TALE-FIGHT-STRATEGIES §7).

## 7. Risks

- **Game scripts that wait for a strike or a knockout:** `tale-confront` (ten strikes in 40 s),
  `tale-fight-down`, `tale-police`, `rest-respawn` and `rest-respawn-load-verify`. All have at
  least twice the time the new pace needs. C1 measures them on CI before touching any timeout.
- **Attack tokens:** a strike holds its token 1.0 s instead of 0.5 s, so two attackers alternate
  more slowly. Accepted.
- **Save and load:** the fight, the wind-up, a dodge and a block are transient, as the fight is
  today (`FightState`, `StaminaBudget`). A save in the middle of one loses it.
- **A slower attacker is easier to walk away from.** `TimeoutSeconds` (30 s without a strike)
  stays, and counts from the last strike.
- **The tap-run dodge delays running by 0.25 s.** If that feels sluggish, run starts at once and
  a tap still dodges; it is decided by playing it, inside C2.
