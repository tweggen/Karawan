# On-foot combat — GTA-like fights, soulslike logic (plan)

> Follows [TALE-S4B-CONFRONTATION.md](TALE-S4B-CONFRONTATION.md) (S4b, done). Folds in
> [SOULSLIKE-COMBAT.md](../../../roadmap/proposed/SOULSLIKE-COMBAT.md) (2026-12-07), which stays as
> the survey and the option detail. **Status:** decided (owner, 2026-12-16); tickets under epic KAR-584 · **Written:** 2026-12-16 ·
> Line references are from `origin/master` at `60002a8c`.

## 0. Why

Owner, 2026-12-16, after a play session:

- They punched an NPC that looked like a police officer. It punched back twice, and when they kept
  punching, it ran away. *"It is unrealistic for a police officer to run away."*
- They want fight strategies defined per group, and NPC health shown during a fight.
- *"For the time being, one fight strategy should be fine for all types of connections (gang,
  police)."*
- The fight strategies should follow the behaviour/strategy class family already in place.
- **The direction:** *"In the end the idea is to have a GTA like fight behavior in the broadest
  sense, but soulslike combat logic (to make the respawn more explainable)."*
  - **GTA-like:** fights happen anywhere in the open city, with anyone. Who an NPC is decides how
    it reacts: it fights, flees, or calls its friends. There are no arenas and no scripted
    encounters, and TALE state starts the fights (S4b).
  - **Soulslike logic:** health and stamina, a bar over every opponent, and rest points
    (polytopes) with flasks. Losing sends the player back to the last place they rested. The
    respawn then has a reason in the world, instead of the player simply getting up where they
    fell.
- Also on the record: the NPCs' names make the world feel relatable (owner). Where this plan
  shows an NPC, it shows its name.

The plan is staged so the first stage fixes what was seen, without waiting for the rest:
- **Stage A, the fight itself (§3):** who fights, NPC fight health, being knocked down, and the
  health bars.
- **Stage B, soulslike logic (§9):** the attack binding, rest points with the respawn, flasks and
  stamina.
- **Stage C, readable combat (§9.4):** wind-up, dodge, block and lock-on. It needs animation clips
  that do not exist yet.

## 1. What actually happened (measured in the code, not assumed)

1. **It was most likely not a police officer.** The Police Officer role (`authority`,
   `models/nogame.roles.json:107`) has no `onAssault` entry, so it never fights back: it flees at
   the first punch (`ConfrontationRules.HitsBack`, `JoyceCode/engine/tale/Confrontation.cs:105`).
   Only `drifter` (`:79-80`) and `hustler` (`:279-280`) fight back.
   - Neither role has a model list (`"models": null`), so both draw from the full default pool
     `NpcNames.DefaultModels` (`JoyceCode/engine/tale/NpcNames.cs:16-29`).
   - That pool contains `man_police_Rig.fbx` and `woman_police_Rig.fbx`.
   - So a hustler or a drifter can wear a police uniform, and this one did.
2. **Why it ran: fear ends every fight, and NPCs have no fight health.**
   - The assault that starts a fight adds fear +0.25 (`models/nogame.interactions.json:154`).
     Every punch that lands during the fight is `defend_self`, which adds another +0.25 (`:308`).
   - `ConfrontBehavior` breaks off as soon as fear is above `FearCeiling` (0.5)
     (`nogameCode/nogame/characters/citizen/ConfrontBehavior.cs:165`) and the NPC flees.
   - Starting fear is 0.05-0.2. So an NPC that hits back runs after the first or second punch
     that lands in the fight, whatever its role or group.
   - There is no NPC health in the fight at all. `CharacterState.Health` (100) exists but nothing
     uses it. The TALE property `health` (0.9-1.0) feeds storylet selection only.
3. **Nothing shows how a fight is going on the NPC's side.** The player's own health is a bare
   number on the OSD (`nogameCode/nogame/modules/osd/Scores.cs:77`).

## 2. The class family this builds on

- `AOneOfStrategy` (`JoyceCode/engine/behave/strategies/AOneOfStrategy.cs`) runs one of several
  `IStrategyPart`s. It is an `IStrategyPart` itself, so strategies nest.
- `AEntityStrategyPart`: one part of an entity's strategy. Its `OnEnter`/`OnExit` installs and
  removes an `ABehavior`, which does the per-frame work.
- `TaleEntityStrategy : AOneOfStrategy` (`TaleEntityStrategy.cs`) has the parts `activity`,
  `travel`, `flee`, `recover`, `confront` and `walkup`. `confront` is `ConfrontStrategyPart` plus
  `ConfrontBehavior` (`:1164`, `:1209`).
  - An interruption (`flee`, `recover`, `confront`, `walkup`) resumes the part that ran before it
    (`_capturePreInterruptStrategy`, `GiveUpStrategy`).
- The rules are pure and tested in `engine.tale`: `ConfrontationRules`, `ConfrontationBook`,
  `ApproachRules`. The game side only asks them.

**The proposal keeps exactly that shape:**
- A fight becomes a strategy of its own, `FightStrategy : AOneOfStrategy`, placed in
  `TaleEntityStrategy`'s `confront` slot.
- Its parts are the phases of a fight.
- Which fight strategy an NPC uses, and with which numbers, is a pure rule chosen by group (then
  role), in `engine.tale`.
- A new kind of fighting later (police arrest, a gang that scatters) is another part or another
  `FightStrategy` subclass. It is never a new branch inside `TaleEntityStrategy`.

## 3. Design

### 3.1 Who fights, and with which style (pure, `engine.tale`)

`FightStyle` is a record:

| Field | Brawl (the one style for now) | Meaning |
|---|---|---|
| `Id` | `brawl` | |
| `MaxHealth` | 500 | fight health, in the player's units (the player has 1000) |
| `PunchDamage` | 100 | what one of the player's landed punches costs the NPC |
| `StrikeDamage` | 100 | what the NPC's strike costs the player (today's `ConfrontationRules.StrikeDamage`) |
| `FleesOnFear` | false | fear no longer ends a fight once it started |
| `Down` | knocked down | what happens at 0 fight health (§3.3) |

`FightStyles.For(npc, role, groupType)` picks the style, in this order:
1. the group's type: `criminal` gives `brawl`, and `patrol_unit` gives `brawl`;
2. otherwise the role: `authority`, `drifter` and `hustler` give `brawl`;
3. otherwise no style, and the NPC flees as today.

All of it is in code (`FightStyles`), not in a new JSON file. A new file included from
`nogame.json` would re-bake every scenario on every machine (a recorded convention), and nothing
here needs to be data yet.

`ConfrontationRules.HitsBack` becomes `Fights(npc, role, groupType)`: true when there is a style,
and the NPC's fear is at most the ceiling *or* the style ignores fear for starting (**D2**).
`BacksUp` and `EnforcesRacket` read the same style instead of `role.FightsBack`.

### 3.2 Fight health (transient)

- A `FightHealth` component goes on the NPC's entity when the fight starts:
  `MaxHealth` times the TALE `health` property (0.9-1.0), so a sick NPC starts a little lower.
  It is removed when the fight ends.
- `ConfrontBehavior._onPlayerPunch` lowers it by `PunchDamage` when a punch lands (`:78`). The
  stagger and push-back stay as they are.
- It is an ECS component, so the HUD (§3.6) finds every fighter with one query, and the game
  scripts can read it.
- It is not saved, as a confrontation is not saved today. Whether a beating lowers the TALE
  `health` property afterwards is **D4**.

### 3.3 `FightStrategy` and its parts (nogame, `characters/citizen/fight/`)

> **Built (KAR-587, 2026-12-16)**, with these differences from the text below:
> - The classes stay in `nogameCode/nogame/characters/citizen/` beside the other parts, and the
>   engage part keeps its names, `ConfrontStrategyPart` and `ConfrontBehavior`.
> - The fight's end reason, its fight health and its outcome live on `FightStrategy`.
> - The part order and the outcome mapping are pure, in `FightPhases`, so xUnit covers them.
> - `brawl` no longer has `FleesOnFear`.
> - New events for game scripts: `tale.confront.down`, `.up`, `.outcome` and `.resumed`.

`FightStrategy : AOneOfStrategy` sits in the `confront` slot of `TaleEntityStrategy`:

| Part | Class | What it does | Gives up to |
|---|---|---|---|
| `engage` | `EngageStrategyPart` + `ConfrontBehavior` (renamed `EngageBehavior`) | notice, close in, strike, stagger: today's behaviour, numbers from the style. The fear break-off (`:165`) applies only if `FleesOnFear`. | `down` at 0 fight health; the parent with the end reason for distance, ship, timeout, blocked, or the player knocked out |
| `down` | `KnockedDownStrategyPart` + `KnockedDownBehavior` | falls, lies for `DownSeconds` (6 s), gets up. Reuses the recover animation (`RecoverStrategy`). **Since KAR-611 it dies instead:** after the 6 s its body is removed | the parent with the reason `down` |

- The parent, `TaleEntityStrategy`, then resumes the routine the NPC was in, as it does after
  `flee` today.
- Outcome reporting is unchanged (`ConfrontStrategyPart._reportOutcome`), but it moves to
  `FightStrategy.OnExit`. `down` reports `LostToPlayer` (today: `fled`).
- A future `flee` phase, for a style with `FleesOnFear`, is the existing `FleeStrategy` added as a
  third part.
- A future police `arrest` phase is a fourth. It is out of scope here.

**Per-group strategies later** means a different `FightStyle` (numbers), a different
`IFightJoinPolicy` (who comes along, §3.4), or a different `IFightTactic` with the parts it needs
(behaviour, §3.5). `FightStyles.For` names which one.
Today every entry is `brawl`, with one `FightStrategy` class.

### 3.4 Fights that involve others: the encounter (owner, 2026-12-16)

> **Built (KAR-588, 2026-12-16)**, with these differences from the text below:
> - `TaleManager.Confrontations` keeps its name; its class is `FightBook`.
> - A grouped NPC that is neither in a gang nor police still calls its groupmates (`GangBackup`), as
>   S4b's T3 did; only an NPC in no group calls nobody.
> - `PoliceBackup` also calls the lead's own unit.
> - New event `tale.confront.joined` (`<npc>:<encounter>:<policy>`).
> - New test selector `police:make`, which makes two nearby NPCs officers (declared test state).

The owner asked for the architecture to be prepared for fights that draw in other gang or police
members. Today a fight is one NPC's affair:
- `ConfrontationBook` keeps one instigator and up to two backups (`MaxInstigators`, `MaxBackups`,
  `Confrontation.cs:155-157`).
- The instigator pushes a `backup` event to its materialised groupmates within 25 m
  (`TaleEntityStrategy._callBackup`, `:418`).
- Each groupmate decides alone (`_mayBackUp`).
- Nothing knows the fight as a whole.

**`FightEncounter`** is pure, in `engine.tale`, and is owned by `ConfrontationBook` (renamed
`FightBook`). It is the fight as a whole:
- its participants, each with a **side** (for now: against the player) and a **fight role**:
  `Lead` (the one who started it), `Backup` (joined), later `Caller` (stays back and calls
  others);
- the target (the player);
- when it started, and its end reason;
- the **attack tokens**: how many participants may strike at the same moment. This is the
  soulslike rule that keeps a group fight readable and fair, the opponents taking turns instead
  of all hitting at once. Now: 2, which is today's behaviour, since a lead and two backups rarely
  all reach striking range together.

Today's `MaxBackups` becomes a field of the encounter's join policy.

**`IFightJoinPolicy`, one per kind of group**, decides who joins an encounter. It is chosen like
the style (§3.1), group type first:

| Policy | Who joins | When | Now |
|---|---|---|---|
| `GangBackup` | materialised groupmates within 25 m | the player's standing with the group ≤ −0.3 and the mate's fear ≤ ceiling (today's `BacksUp`) | **implemented** (today's rule, moved) |
| `PoliceBackup` | any police officer (`authority`) within 40 m, whatever their group | always: police help police | **implemented** (new: the "involving police members" the owner asked for) |
| none | nobody | | for every other NPC |

- A joining NPC enters its own `FightStrategy` (§3.3) as a participant of the same encounter. The
  `backup` event carries the encounter id.
- Later policies plug in without touching `TaleEntityStrategy`: a gang calling members from its
  hangout (beyond 25 m, arriving on foot), police calling a patrol car.

### 3.5 Advanced individual strategies: tactics (owner, 2026-12-16)

> **Built (KAR-589, 2026-12-17)**, with these differences from the text below:
> - `IFightTactic`, `BrawlTactic`, `FightTactics.For`, the part names (`FightParts`) and the
>   tactic's inputs (`FightSituation`) are pure, in `engine.tale` (`FightTactic.cs`); its output is
>   a `FightMove` (a part and a distance; no part ends the fight).
> - The encounter's inputs come from `FightBook.SituationOf`: role, allies still in it, their mean
>   fight health (each participant reports its own, `ReportFightHealth`), token free.
> - New part `hold` (`HoldStrategyPart` + `HoldBehavior`): close in to the distance and stand,
>   facing the player. It does not back away from a player who walks up.
> - What the parts share across a change of part (position, the notice, the 30 s strike clock, the
>   strike rhythm, the stagger) is `FightState`; the fight's checks, the player's punches and the
>   stagger are `AFightBehavior`'s, the base of `ConfrontBehavior` and `HoldBehavior`.
> - Brawl keeps an engaging NPC within 3 m engaged when both tokens are taken: a token is taken
>   for 0.5 s of every 1.2 s strike cycle, and falling back to 3 m each time would make it pace to
>   and fro. It waits for its turn at striking range, as since KAR-588.
> - A tactic ends a fight only when a part gives up (a break-off, or getting up from `down`),
>   never at a re-think.

The owner also asked to prepare for advanced individual strategies. The fight strategy's parts
are therefore not fixed. Each participant has an **`IFightTactic`** that chooses its next part
whenever the current one gives up, and at a fixed re-think interval (0.5 s).

- **Inputs, all pure:** the NPC's style; its fight role in the encounter; its own state (fight
  health, fear, anger, morality: TALE properties); and the encounter's (allies standing, their
  health, attack token free or not, where the player is).
- **Output:** a part name (`engage`, `down`, and later others), plus parameters such as a target
  slot around the player.

| Tactic | Behaviour | Now |
|---|---|---|
| `Brawl` | engage when a token is free, otherwise hold at 3 m facing the player; down at 0 health | **implemented**, the one tactic for everyone (owner: one strategy for now) |
| `Flank` | circle to the player's back before engaging | later |
| `Hesitate` | back off at low health or high fear, re-engage when an ally arrives | later (a gang member who is not a fighter at heart) |
| `Call` | stay out of reach and call the group (`IFightJoinPolicy` from afar) | later |
| `Arrest` | police: once the player is down or yields, arrest instead of strike | later (out of scope, §7) |

- `FightStrategy` is the place where tactic and parts meet: its `GiveUpStrategy` asks the tactic
  instead of following a fixed chain.
- A new individual strategy is then a new tactic, plus the parts it needs, each an
  `AEntityStrategyPart` with an `ABehavior`, as everywhere in the family.
- Which tactic an NPC uses is a pure function beside `FightStyles.For`
  (`FightTactics.For(npc, style, fightRole)`), so it is testable and can later depend on
  personality.

### 3.6 Vitality on screen (`nogame.modules.fight.FightHudModule`)

> **Built (KAR-590, 2026-12-16):**
> - The label over each fighter shows its full generated name, with its fight health as a red
>   gauge behind it.
> - The player's bar sits under the health number, green, labelled "You".
> - Both stay 3 s after the fight.
> - The arithmetic is pure, in `FightHudRules`.
> - Game scripts read the bars with `test.fight.hud`.

- **Above each NPC in a fight with the player** (the instigator and any backups): its name and a
  health bar on a child label entity with an `OSDText`. The bar is a gauge: `OSDText.GaugeValue`
  and `GaugeColor`, which the speed display already uses. This is the pattern `TaleOverlayModule`
  and `NpcLabels` already use.
  - The bar is shown while the fight runs and for 3 s after it ends, so the player sees the
    knock-down.
  - It is refreshed at most 10 times a second, and only for entities with `FightHealth`.
- **The player's own health:** today a number on the OSD. During a fight it is also shown as a
  bar in the same style, so the two can be compared at a glance (**D5**).
- Nothing about NPCs outside a fight is shown. That stays the owner's earlier decision: no
  player-facing standing display.

### 3.7 Fighters never wear a police uniform (bug fix, independent)

- Roles with no model list draw from `NpcNames.DefaultModels`. That should be the pool without the
  two police rigs: only `authority` declares them (`roles.json:128`).
- `nogame.roles.json` is not one of the files the scenario bake watches
  (`Chushi/ConsoleMain.cs:597-608`), but this change is in code anyway.
- It moves every NPC that drew a police rig today. Seeds stay deterministic.

## 4. What changes for the player

- **Before:**
  - A drifter or hustler, sometimes in a police uniform, hits back once or twice, then runs.
  - A real police officer runs at the first punch.
  - The player cannot see how the NPC is doing.
- **After:**
  - Police officers and gang members (any member of a criminal group), as well as drifters and
    hustlers, fight to the end.
  - Five landed punches knock the NPC down. It gets up after a few seconds and walks off.
    (Since KAR-611 it is killed: it lies for a few seconds and its body vanishes for good.)
  - A bar over its head shows how close that is.
  - Nobody outside the police wears its uniform.
- **Unchanged:**
  - Who starts a fight: grudges, racket enforcement, backup.
  - The strike's damage to the player (100 of 1000).
  - The knock-out and the mugging when the player loses.
  - Merchants, office workers and the like still flee.

## 5. Owner decisions

**All taken as recommended (owner, 2026-12-16)**, plus §3.4 and §3.5 (prepare the encounter and
the tactics). Stage C's decisions come when it is planned.


- **D1. Who fights.**
  - *Recommended:* members of criminal groups and patrol-unit groups whatever their role,
    `authority` everywhere, and `drifter`/`hustler` as today.
  - *Alternative:* by role only, adding `authority`.
- **D2. Does fear still stop an NPC from STARTING a fight?**
  - *Recommended:* yes for drifters, hustlers and gang members (a terrified gang member does not
    attack). No for police: an officer who is hit always responds.
  - This is a style flag, `StartsDespiteFear`, so the one style becomes two numbers only if you
    say so. With the recommendation, `brawl` carries `StartsDespiteFear` for `authority` and
    `patrol_unit` only.
- **D3. How much a fight takes.**
  - *Recommended:* NPC fight health 500 and punch damage 100, so five landed punches.
  - The NPC strikes about every 1.2 s for 100 of the player's 1000, so the player wins a
    one-on-one they commit to, and loses to a group (backups).
- **D4. Does a beating last?**
  - *Recommended:* no TALE `health` change now; `lost_to_player` already records the defeat
    (fear +0.2, reputation −0.1, fact).
  - *Alternative:* knock the TALE `health` property down by 0.2, which would feed desperation
    and the storylets.
- **D5. What is on screen.**
  - *Recommended:* a bar over each NPC in the fight with you, plus your own health as a bar during
    a fight.
  - *Alternative:* the NPC bars only.
- **D6. Uniforms.**
  - *Decided* (owner, 2026-12-16): only officers wear the police rigs. Kept simple (KAR-583).
- **D7. Where the player wakes after losing** (SOULSLIKE §5 Q1; it changes S4b D1).
  - *Recommended:* at the last polytope they rested at, with 1000 health and the flasks refilled.
    This is what makes the respawn explainable.
  - Where they fell, with 300 health as today, only if they never rested, or the saved rest point
    no longer exists after a world regeneration.
  - The mugging (20 % cash to the attacker) stays.
- **D8. What a polytope is.**
  - *Recommended:* a rest point the player uses on purpose ("E to rest", like "E to talk"). It
    heals, refills the flasks and becomes the respawn point.
  - Touching the ball no longer consumes it. The ship no longer heals at it.
  - A rest never resets TALE: no NPC, grudge or racket is reset.
- **D9. Cubes and flasks** (SOULSLIKE §2.3, §5 Q4).
  - *Recommended:* every 100 cubes raise the flask maximum by one, up to 5.
  - Flasks refill only at a rest. One flask heals 400.
  - Cubes are plentiful and can be farmed from the ship, so as a direct currency for refills they
    would make flasks endless.
- **D10. Stamina.**
  - *Recommended:* yes, in stage B, after the rest points: 100 points, regenerating 30/s after
    0.6 s without spending.
    - A punch costs 15 and running 10/s. Block and dodge come with stage C.
    - *Changed (KAR-610, owner, 2026-12-19):* running costs nothing. The owner does not like
      sprint stamina in soulslikes and wants this game to differ.
  - The test verbs refill stamina, so the game scripts never depend on it.

## 6. Work packages → tickets

Each is one PR with the usual gates. They are listed in order; W0 and B1 are independent of the
rest. Stage B starts after W2.

| WP | Ticket title | Content | Done when |
|---|---|---|---|
| W0 (KAR-583) | Police rigs are worn by police officers only | §3.7 | xUnit: no role other than `authority` can draw a police rig, over the shipped seeds |
| W1 (KAR-585) | Fight styles: who fights, chosen by group then role | §3.1. `FightStyle`, `FightStyles.For`, `ConfrontationRules.Fights`, `BacksUp`/`EnforcesRacket` on the style. Owner rule change recorded in thinktank | xUnit for each D1/D2 case. Game script: punching a police officer starts a fight |
| W2 (KAR-587) | `FightStrategy` with engage and knocked-down phases, and NPC fight health | §3.2, §3.3. `ConfrontStrategyPart` becomes `FightStrategy` + `EngageStrategyPart`; `FightHealth` component; `KnockedDownStrategyPart`; fear break-off only for `FleesOnFear` | xUnit (damage, the phase transitions in a harness). Game script `tale-fight-down`: five landed punches put a fighter down, it gets up and resumes its routine, `lost_to_player` is reported |
| W2b (KAR-588) | Fight encounter: participants, join policies (gang and police backup), attack tokens | §3.4. `FightEncounter` in `FightBook`, `IFightJoinPolicy` with `GangBackup` (today's rule moved) and `PoliceBackup` (new), tokens | xUnit for both policies and the tokens. Game script: punching an officer with another officer near brings the second into the same fight |
| W2c (KAR-589) | Fight tactics: the hook, and Brawl | §3.5. `IFightTactic`, `FightTactics.For`, `FightStrategy.GiveUpStrategy` asks the tactic, `Brawl` holds at 3 m without a token | xUnit: Brawl's choices for each input. The fight scripts unchanged in outcome |
| W3 (KAR-590) | Fight HUD: NPC health bars, and the player's own | §3.6 | Game script reads the label of the fighter; screenshot in the PR |
| W4 | Docs and conventions | TALE-S4B plan §2.1 points here; conventions updated ("drifters and hustlers hit back… all other roles flee" is superseded) | Folded into W1 (KAR-585) |
| B1 (KAR-586) | Attack is a bindable action with a gamepad button | §9.1 | `<fire>` is gone from `InputController._codeToMouseButton`; `attack` is in `nogame.bindings.json` with a mouse button and RB; touch unchanged |
| B2 (KAR-591) | Polytopes are rest points, and losing wakes you at the last one | §9.2, D7, D8 | Game script: rest, walk away, lose a fight, wake at the polytope with 1000 health. The rest point survives save and load |
| B3 (KAR-593) | Flasks, their maximum raised by cubes | §9.3, D9 | Game script: drink heals 400; a rest refills; 100 cubes add a flask. HUD shows the flasks |
| B4 (KAR-592) | Stamina | §9.3, D10 | Running and punching spend it, and the HUD shows it as a gauge. The fight scripts still pass with the test verbs refilling it |
| C | Readable combat: wind-up, dodge, block/parry, lock-on | §9.4 | Planned once A and B are in, and the clip source (SOULSLIKE §6) is decided |

## 7. Not in this plan

- Police arresting the player, wanted levels, police calling other police. These are the GTA-like
  layer's next step, and they get a plan of their own.
- Different styles, join policies beyond gang and police backup, and tactics beyond Brawl. The
  hooks are there (§3.3-§3.5), and one of each is used for now.
- NPC weapons, NPCs fighting each other, health regeneration outside rests and flasks.
- ~~NPC death. A fight ends in a knock-down, never a killing.~~ Overturned by the owner in KAR-611
  (2026-12-21): losing a fight kills. The NPC falls, lies for `DownSeconds`, and its body is taken
  out of the world for good (`TaleManager.Kill`); being run over kills too.
- The fear-driven flight of non-fighting roles. It stays as it is.

## 8. Risks

- **The game scripts pinned on today's fight:** `tale-confront` expects a fight that ends in
  `fled` (`models/tests/game/tale-confront.json:156`), and `tale-racket` stages a fight too. Both
  are re-read in W2 and updated where `down` replaces `fled`.
- **Longer fights mean more backup involvement.** A fight now lasts 5 landed punches instead of
  1-2. Measure it with the existing confrontation counters before tuning D3.

## 9. Stage B and C: soulslike logic (from SOULSLIKE-COMBAT.md)

SOULSLIKE-COMBAT.md has the survey, the files each idea touches, and the controls table. Only what
this plan decides or changes is repeated here.

### 9.1 Attack is an action (B1)

`<fire>` is hard-wired to mouse button 0 in `InputController._codeToMouseButton`
(`JoyceCode/builtin/controllers/InputController.cs:555-561`) and is not in
`models/nogame.bindings.json`. So it cannot be rebound, and a gamepad has no attack at all.
- Make it an `attack` action like every other one: mouse button 0, and RB on the gamepad.
- The touch fire button pushes the action, never a fake key (the input rule).
- Nothing else here needs a decision, so this can go first.

### 9.2 Rest points and the respawn (B2)

> **Built (KAR-591, 2026-12-17)**, with these differences from the text below:
> - The prompt is `RestBehavior` (an `ANearbyBehavior`, like "E to Talk") on the polytope's ball,
>   within 5 m of the ball, on foot only (new hook `ANearbyBehavior.IsAvailable`).
> - `GameState.LastRestPoint` is a `RestPointRecord`: cluster `IdString`, fragment index `"i,j,k"`,
>   the ball's position and the spot the player rested at. Waking puts the player back on that
>   spot, which is beside the stand and on the floor by construction (`FloorAt` refines the height).
> - "No longer exists": `RestPoints.WakeSpot` uses the polytope as placed this session (moving the
>   spot with it if it moved), else the saved spot if the cluster at the saved ball is still the saved
>   cluster, else where the player fell.
> - Knocked out in the ship: the player gets out (the ship stays), then is put at the rest point.
> - `PolytopeVanishBehaviour` is gone; touching the ball does nothing. Flasks come with B3.
> - Game scripts `rest-respawn` and `rest-respawn-load-verify` (verbs `test.player.walkToRest`,
>   `test.player.restPoint`; events `nogame.player.rested`, `nogame.player.woke`).

- **Stable identity:** a polytope is placed seeded per cluster and fragment
  (`GeneratePolytopeOperator`), at most one per fragment. Its saved identity is
  `(cluster IdString, fragment index)`, a stable name and never a registration order (the
  persisted-id convention).
  - A world regeneration (a `DbVersion` bump) can move it; the fallback is D7's.
- **Resting:**
  - "E to rest" appears within a few metres of the polytope.
  - Resting heals to 1000, refills the flasks, and saves `GameState.LastRestPoint`: the identity
    and the position.
  - `NumberPolytopes` counts rests (the HUD shows it already).
- **Losing:** `KnockoutModule` fades as today, then places the player at the rest point instead of
  where they fell (D7).
  - The player is placed on foot, next to the stand, on the floor (`PlayerApproach.FloorAt`, as
    for an NPC), never inside it.
  - The ship stays where it was. Walking back to it is part of the price, as in a soulslike.
- **What a rest does not do:** touch TALE. NPCs, grudges, the racket and standing carry on.
  The society is not a dungeon that resets.

### 9.3 Flasks and stamina (B3, B4)

> **Flasks built (KAR-593, 2026-12-17)**, with these differences from the text below:
> - The rules are the pure `Flasks` and `FlaskDrink`; `FlaskModule` runs the drink and heals into
>   `GameState.Health` (never above 1000).
> - `drink` is a bindable action: R and gamepad B. `WalkController` stands the player still and
>   throws no punch while drinking.
> - A drink spends its charge at the start. It is refused while striking, knocked out, at full
>   health, or with no charge left (`nogame.player.drinkRefused`). A hit interrupts it
>   (`KnockoutModule.NoteHit`, every source of damage): what it gave so far stays.
> - A flask the cubes add arrives empty: flasks refill only at a rest (`RestBehavior`). Cube
>   collection goes through `FlaskModule.CollectCubes`.
> - The HUD shows "Flask charges/max" left of the health number.
> - Game scripts `flasks` and `flasks-load-verify` (verbs `test.player.flasks`,
>   `test.player.addCubes`).
>
> **Stamina built (KAR-592, 2026-12-17)**, with these differences from the text below:
> - The budget is the pure `StaminaBudget` (100, 30/s after 0.6 s, punch 15, running 10/s), owned
>   and ticked by `PlayerStaminaModule`.
> - A punch is refused only at 0: with 5 left it is thrown and stamina drops to 0.
> - Running down to 0 leaves the player winded: they walk until stamina is back to 20
>   (`RunResumeAt`). Without that the walk would stutter, a frame of running per regenerated frame.
>   **Removed by KAR-610 (owner):** running costs no stamina, so there is no winded state and no
>   `RunCostPerSecond`/`RunResumeAt`. Stamina regenerates while the player runs.
> - The gauge is a thin yellow bar under the player's health bar. It shows while the health bar shows
>   and whenever stamina is not full, so a sprint outside a fight shows it too.
> - `test.player.punch` and every walking verb (`_walkTo`) refill stamina first.

- **Flasks:**
  - New saved fields: `GameState.FlaskCharges` and `FlaskMax`. Missing fields take their defaults,
    so no `DbVersion` bump.
  - A `drink` action heals 400 over 1 s. It cannot be used while striking, and a hit interrupts
    it. Until there is a drink clip, the player stands still for that second.
  - Cubes raise `FlaskMax` (D9).
- **Stamina:**
  - A transient value, not saved, owned by a small `PlayerStamina` module.
  - `WalkController` asks it before a punch or a run step. At 0 a punch is refused and running
    falls back to walking.
- **HUD:** the player's health (W3's bar), stamina as a gauge below it, and the flask count.

### 9.4 Stage C, readable combat

> **Planned (2026-12-18)** in [TALE-FIGHT-STAGE-C.md](TALE-FIGHT-STAGE-C.md): wind-up, dodge,
> block and parry, lock-on and touch, all with stopgap animations from clips that exist; real clips
> come after an owner decision.

Readable combat means:
- the NPC's strike gets a visible wind-up of 0.4-0.6 s instead of 0.1 s;
- a dodge with invulnerability;
- block and parry;
- lock-on.

Without the wind-up, dodge and parry are pointless. It retunes S4b's numbers and the fight
scripts, and it needs roll, block, drink and hit-reaction clips (SOULSLIKE §6). It is planned once
stages A and B are in and the clip source is decided.
