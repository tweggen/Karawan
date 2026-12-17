### KAR-589: fight tactics - the IFightTactic hook, and Brawl (combat W2c) (2026-12-17)

**What.** Plan `docs/tale/plans/proposed/TALE-FIGHT-STRATEGIES.md` §3.5 (owner, 2026-12-16: prepare
for advanced individual strategies). A fighter's next part is no longer a fixed chain
(engage → down → routine). Its tactic chooses it, when a part gives up and every 0.5 s while it
engages or holds.

- **Pure, in `engine.tale` (`FightTactic.cs`):**
  - `IFightTactic.Next(FightSituation) → FightMove`.
  - The situation holds: style, fight role, current part, broken off / went down, fight health,
    fear, anger, morality, allies, their mean health, token free, player distance.
  - `FightTactics.For(npc, style, role)` gives Brawl to everyone (owner: one strategy for now).
- **`BrawlTactic`:**
  - after `down`: the fight is over;
  - at 0 health: `down`;
  - broken off for any other reason: over;
  - token free (or its own): `engage`;
  - engaging within 3 m: stays `engage`, waiting its turn at striking range;
  - otherwise: `hold` at 3 m.
- **New part `hold`** (`HoldStrategyPart`, `HoldBehavior`): close in to 3 m and stand facing the
  player; punches still land.
- **Shared fight frame:** `AFightBehavior` (the fight's checks, the player's punches, the stagger,
  the re-think) is the base of `ConfrontBehavior` and `HoldBehavior`. `FightState` carries what
  must survive a change of part.
- **`FightBook`:** `SituationOf(npc)` (role, allies, their health, token free) and
  `ReportFightHealth`.
- `FightPhases.After` is gone; the tactic replaces it.

**What changes for the player.** Little, by design. A third fighter who arrives while both others
strike now waits 3 m off instead of at arm's length. Gang and police backups are capped at two, so
this needs a lead and two backups with both tokens taken.

**Tests.**
- `FightTacticTests`: Brawl's choice for each input (start, hold, engage, token taken in and out of
  3 m, 0 health, each break-off, after down); role, allies, fear and style change nothing; the
  book's situation and health reports.
- `FightHealthTests`: the old part-order test now reads Brawl.
- `CharacterAnimationDriverTests`: the scan follows a behaviour's base class, so `HoldBehavior`
  counts as animated through `AFightBehavior`. It still fails when the base stops driving.
- Game scripts: the fight scripts (`tale-confront`, `tale-fight-down`, `tale-police-backup`,
  `tale-racket`, `tale-sides-fight`) have the same outcomes.
