# On-foot combat, stage C — readable combat (plan)

> Follows [TALE-FIGHT-STRATEGIES.md](TALE-FIGHT-STRATEGIES.md) §9.4 (stages A and B, done under
> epic KAR-584). Option detail and the controls survey are in
> [SOULSLIKE-COMBAT.md](../../../roadmap/proposed/SOULSLIKE-COMBAT.md) §2.5, §2.6, §3, §6.
> **Status:** proposed, owner asked to lay it out and start (2026-12-18); epic KAR-599 · **Written:** 2026-12-18 ·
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

- **The NPC strike** (`nogameCode/nogame/characters/citizen/ConfrontBehavior.cs:84-130`): it takes
  an attack token, plays `Punch_RightHand` once from frame 15, tests the hit 0.1 s in
  (`StrikeLands`: 1.6 m, ±60°), and ends after 0.5 s. The next strike comes 1.2 s after the last
  started. A hit costs 100 of the player's 1000.
  - Frames 0-14 of the clip are never shown: both the NPC and the player start at 15
    (`WalkController.cs:499`).
  - A player punch that lands during a strike breaks it off (`OnStruck`, `:38-43`) and staggers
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
  30/s after 0.6 s without spending; a punch costs 15, running 10/s; refused only at 0.
- **Controls** (`models/nogame.bindings.json`): attack is LMB / RB, run Left Shift / LB, jump
  Space / A, drink R / B, interact E / Y, change (get in and out) F / X. The right stick, pressed,
  zooms. RMB, MMB and both triggers on foot are free. Gamepad triggers are axes
  (`GamepadTrigger:n` with a range modifier), not buttons.
- **The camera** (`JoyceCode/builtin/controllers/FollowCameraController.cs`) follows the player's
  orientation and movement, with mouse and stick offsets. It has no target mode.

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
  - costs 20 stamina; refused at 0, like a punch;
  - no punch, drink or second dodge until it ends. It never runs off a ledge (the walk's own
    collision and floor rules apply to the dash).
- **Stopgap look:** the `Running_Jump` clip (already in the player's pack) over the dash.

### 2.3 Block and parry (C3)

- **Control (recommended):** hold RMB / LT. A trigger becomes a held button above half travel. The
  bindings gain that once, for any action, rather than a special case.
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
- **Flinch:** a strike that lands (not blocked, not dodged) stops the player for 0.3 s: no punch,
  dodge or block. A drink is already interrupted (`KnockoutModule.NoteHit`).
- **Stopgap look:** the guard is the player's `Punch_LeftHand` clip held at its raised-fist frame.
  The frame is chosen by looking at it in the game, not guessed.

### 2.4 Lock-on (C4)

- **Control (recommended):** MMB on the mouse; on the gamepad a **click of the right stick without
  moving it** (pressing and moving it still zooms).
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

### 2.5 Touch (C5)

- Two new on-screen buttons on foot, dodge and block. Each pushes
  `INPUT_ACTION_PRESSED` / `_RELEASED` with its action, never a fake key (the input rule).
- Lock-on on touch is automatic: the first attacker of a fight is locked, and tapping another
  attacker switches to it. Five buttons do not fit.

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
- Stamina becomes the fight's real budget: punches, dodges and blocks all spend it.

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

Each package gets a game script in the style of `tale-confront`: the NPC winds up
(`tale.confront.windup`), the script answers with a test verb (`test.player.dodge`,
`test.player.block`), and expects `dodged`, `blocked` or `parried`, never a fixed wait.

## 6. Not in this plan

- NPCs that block or dodge the player's punches: a later `IFightTactic` (a `Guard` tactic),
  through the hook KAR-589 built.
- Heavy attacks, kicks as a second attack (`Kick_LeftFoot` exists), weapons, NPC death.
- Police arrest and wanted levels (TALE-FIGHT-STRATEGIES §7).

## 7. Risks

- **Game scripts pinned on today's strike timing:** `tale-confront` (ten strikes in 40 s),
  `tale-racket`, `tale-sides-fight`, `tale-fight-down`, `tale-police`, `tale-police-backup`,
  `walk-health`. C1 re-reads every script that waits for a strike or a knockout and measures the
  new times on CI before narrowing any timeout.
- **A slower attacker is easier to walk away from.** `TimeoutSeconds` (30 s without a strike)
  stays, and counts from the last strike.
- **The tap-run dodge delays running by 0.25 s.** If that feels sluggish, run starts at once and
  a tap still dodges; it is decided by playing it, inside C2.
