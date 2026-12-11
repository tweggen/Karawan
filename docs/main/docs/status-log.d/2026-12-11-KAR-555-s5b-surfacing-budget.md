### KAR-555 — TALE S5-b: the surfacing budget, the standing mix, markers on the surfaced set (2026-12-11)

Work package S5-b of `docs/tale/plans/proposed/TALE-S5-SURFACING.md` (§3.2, §3.3, §4), with owner
decisions D1 (at most 3) and D2 (latent offers still ask).

**What was built.**
- **`SurfacingBudget`** (pure, `JoyceCode/engine/tale/`, `TaleManager.Surfacing`). Of the scan's
  opportunities, at most 3 are surfaced within 100 m; the rest are latent.
  - Nothing new is surfaced while 3 are surfaced within 100 m.
  - A surfaced opportunity stays until it leaves the scan (done, accepted, declined) or is beyond
    120 m. One slot is filled per update.
  - Nothing is surfaced while a request quest runs.
  - The choice: NPCs the player knows (a `Trust[-1]` entry, a favour, or the group's standing at
    the connected threshold), then the level's mix, then variety, then distance.
  - The mix: below Connected a trust-gated request or a hook stays latent; from Connected on they
    come first.
- `Opportunity` gained a stable `Id`, its `Type` (the request type, the storylet of a situation)
  and the other side of a situation.
- **`TaleManager.StandingOverride`** and the verb **`test.player.standing <level|measured>`**
  (reports `test.player.standingIs`). Every standing reading reports the override: the dialogue
  props, the mix and the pane. It is never saved; a load clears it and the surfaced set.
- **In the game**, `TaleModule` updates the budget once a real second
  (`OpportunityProbe.UpdateSurfacing`: the materialised NPCs out to 120 m, at the player's standing
  level). Readers:
  - `RequestMarkerModule` marks only surfaced requests;
  - the overlay prints `S:` for surfaced and `L:` for latent;
  - the TALE pane shows "surfaced n / latent m at <level>" and lists both sets;
  - the hourly `talemetrics` line;
  - `test.tale.opportunities surfaced` reports `surfaced <s> latent <l> at <level>`.
- **Tests:** `SurfacingBudgetTests` (xUnit) covers:
  - one slot per update, up to 3;
  - never a new surfacing while 3 are surfaced;
  - walking away keeps what is surfaced to 120 m;
  - standing still for 600 updates (10 game minutes) changes nothing until an opportunity ends;
  - the choice order, the level mix, the request quest, the situation id, the override, `TraitsOf`.

**Measured** (`OpportunityDensityPerfTests`, all 8 baked medium scenarios in Ufyo, a fresh budget
filled at each of 400 street points per sampled hour, anonymous level):
- **Every point with any opportunity got at least one surfaced**, at every sampled hour in every
  scenario. The budget never hides the only offer.
- **At least one surfaced, 10:00-20:00: 73-76 % of street points** (medium/0..7: 75, 76, 73, 76,
  74, 74, 75, 75 %). The plan's gate is 75 %: met in five scenarios, missed by 1-2 points in three.
  The misses are points where nobody within 100 m offers anything at all, so this is the city's
  offer density (KAR-503's topic), not the budget.
- **Latent share 10:00-20:00: 5-25 %**, highest in the afternoon and evening, when more than 3
  NPCs offer near a point.

**Not done here:** the walk-up with a request (S5-c, KAR-556); hooks and rumours (S5-d, KAR-557).
