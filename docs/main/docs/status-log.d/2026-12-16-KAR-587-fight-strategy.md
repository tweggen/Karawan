### KAR-587: NPCs have fight health and go down - FightStrategy with engage and knocked-down parts (2026-12-16)

**Why:**
- Combat W2 of `docs/tale/plans/proposed/TALE-FIGHT-STRATEGIES.md` (§3.2, §3.3), owner decisions D3
  and D4.
- Until now a fight ended when the NPC's fear rose above the ceiling. Every landed punch adds
  +0.25, so a fighter ran after one or two punches, and a fight could not be won by fighting.

**Change:**
- `engine.tale.FightStyle` gains `MaxHealth` (500) and `PunchDamage` (100). `brawl` no longer has
  `FleesOnFear`, so no fight style breaks a running fight off for fear. A backup with no style of
  its own still does.
- `engine.tale.FightHealthRules`: the start health is `MaxHealth` times the TALE `health` property;
  the rules also cover a punch's damage and when the NPC is down.
- New transient ECS component `engine.tale.components.FightHealth`:
  - it is on the NPC's entity while the NPC fights, for the HUD (KAR-590);
  - it is never saved;
  - it changes no TALE property (D4).
- `FightStrategy : AOneOfStrategy` is TaleEntityStrategy's `confront` part. Its parts:
  - `engage`: the former `ConfrontStrategyPart` and `ConfrontBehavior`;
  - `down`: new, `KnockedDownStrategyPart` and `KnockedDownBehavior`. The NPC falls with the
    recover animation, lies for 6 s, and gets up.

  The parent then resumes the NPC's routine.
- The end reason, the fight health and the outcome report move to `FightStrategy`, and the report
  is made in its `OnExit`. A fight that ends `down` reports `lost_to_player`.
- `FightPhases` holds the part order and the outcome mapping. It is pure, so xUnit links it.
- New events:
  - `tale.confront.down` and `tale.confront.up`;
  - `tale.confront.outcome` (`<npc>:<interaction>`);
  - `tale.confront.resumed` (`<npc>:activity|travel`).

**Tests:**
- xUnit `FightHealthTests`:
  - five punches put a fighter down;
  - the TALE health scales the start health;
  - the phase order;
  - the outcome of every end reason.
- `FightStylesTests` and `ConfrontationRulesTests` now expect that fear ends no styled fight.
- Game scripts:
  - `tale-confront` part 2 now expects five punches and `:down` where it expected `fled`.
  - New `tale-fight-down`, in CI lane B: five punches put a hustler down, it gets up, the fight is
    reported `lost_to_player`, and the NPC resumes its routine.
  - `tale-police`: only the wording changed.
