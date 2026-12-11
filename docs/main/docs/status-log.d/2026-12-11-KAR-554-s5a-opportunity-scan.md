### KAR-554 — TALE S5-a: the opportunity scan, the PressureBook, the debug views, the density Perf test (2026-12-11)

Work package S5-a of `docs/tale/plans/proposed/TALE-S5-SURFACING.md` (§3.1, §3.6, §4).

**What was built.**
- **`OpportunityScan`** (pure, `JoyceCode/engine/tale/`). For the NPCs that can be met around a
  point, it lists everything within 100 m, nearest first:
  - a `request`: an S3 offer;
  - an `approach`: the racket's walk-up offer;
  - a `situation`: a pressure record with either side in reach;
  - a `hook`: an empty stub until S5-d.

  Every item names its source. No request is listed while a request quest runs.
- **`PressureBook`** (`TaleManager.Pressure`) records who presses whom.
  - It is stamped in `TaleSocialRules.ApplyEncounterConditionals` when the matched branch of
    `demand_protection`, `offer_protection`, `answer_protection`, `raid_rival` or
    `contest_territory` acts on the encounter partner.
  - It is an optional sink, set only on the live rules of a populated cluster. The DES, the orphan
    rules and the bake stamp nothing.
  - It lives in memory only: a record drops a game day after its last stamp.
- **`ApproachRules.CodeOf`** is the approach driver's rule, moved out of `TaleModule._lookForGrudges`
  unchanged so the scan and the driver share it.
- **In the game**, `OpportunityProbe` runs the scan around the player, over the materialised
  entities or over the NPCs their schedules put on the street. Four places read it:
  - the TALE pane: the placeholder density line became the opportunity line, plus a tree node of
    sources;
  - the overlay: a third line, `S: request`;
  - the hourly `talemetrics` line;
  - the new verb `test.tale.opportunities`, which reports `test.tale.opportunitiesFound`.
- **Tests:**
  - `PressureBookTests`: a stamp for each named storylet; no stamp when a branch does not act on
    the partner, for a storylet outside the set, or for rules without a book; expiry.
  - `OpportunityScanTests`: the scan, and the approach rule as the driver had it.
  - `OpportunityDensityPerfTests` (Perf).

**Measured** with `OpportunityDensityPerfTests`:
- Setup: Ufyo, every baked medium scenario (8, with 133-220 grouped NPCs). One game day of the live
  tick first, then 400 random street points every second hour on day 2. The player can pay.
- **Visible NPCs within 100 m** (mean): 1.6-1.8 at 08:00, 2.4-2.6 at 10-12, 3.3-3.6 at 16:00.
  - These are counted by `NpcDensityCounter`'s "street", which is stricter than the plan's §2
    (`IsInTransit` or at a street segment), so lower than §2's 5-6.
- **Offers within 100 m:** mean 1.0-2.4, median 1-2, p90 2-5.
  - About two thirds of visible NPCs offer, as §2 found.
  - 58-85 % of street points have at least one opportunity.
- **Walk-ups (the racket's offer):** 0.00-0.04 per point.
- **Situations:** 0.00-0.05 per point. Within 100 m of a street point a conflict is practically
  never seen, as §2.1 measured.
- **Pressure records in the whole city at a sample:**
  - 3-43, and **every one of them `answer_protection`**: a group answering a protection request.
  - Not one `demand_protection`, `raid_rival` or `contest_territory` was alive at any sampled hour
    in any scenario.
  - Records stamped over the 38 h: 7-61 per scenario.
- What follows for KAR-553 (how often conflicts arise): today the society's pressure is almost
  entirely the counter-side.
- For S5-b: D1's cap of 3 is above the median of offers on every hour, and at p90 (4-5) it binds.
  So the budget's choosing matters in the busy evening streets, not in the mornings.

**In game:** a headless scratch script (walk, give an NPC a food need, run
`test.tale.opportunities` both ways) reported "1 request" around the entities and 5 street NPCs by
schedule. The materialised NPC with the need was not on the street by its schedule, which is the
difference between the two views that the plan's §7 names.

**Not done here:**
- No CI game script uses the verb yet; S5-b and S5-c's scripts will.
- Surfaced/latent is shown as "surfaced n / latent 0" until S5-b's budget exists.
