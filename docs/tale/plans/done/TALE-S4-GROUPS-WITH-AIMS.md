# TALE S4 — Groups with aims (stage plan)

> Stage S4 of [TALE-EMERGENT-STORIES.md](../proposed/TALE-EMERGENT-STORIES.md) (KAR-442).
> Depends on S2b (the shared rules, requests, interrupts; done) and S1 (group standing; done).
> S4b (NPCs confront the player physically) is **not** in this plan; it gets its own.
> **Status:** done 2026-12-03 (S4-a…e: KAR-516…520; KAR-521, KAR-522 found and fixed on the way, §6.1–6.3); **review GREEN** (Fable, round 3, 2026-12-01; rounds 1–2 YELLOW, all findings worked in, §10); owner decisions D1–D7 taken 2026-12-01 as recommended (§5) ·
> **Written:** 2026-12-01 · Line references are from `origin/master` at `e8b86d61`.

Groups form, gather and dissolve (Phase E, S2b), but they want nothing as groups. S4 gives each
group:
- **needs**, read from its members;
- **relations** to the other groups of its cluster;
- **storylets** keyed on both: conflict, protection, leaving.

The same shared rules run them in the bake (DES) and live, so a cluster the player enters already
has its rivalries.

## 1. What S4 found in the code

1. **A group carries no state of its own.** `RuntimeGroup` (`ClusterSocialState.cs:14-38`)
   holds id, type, name, members, hangout and `Authored`. It has no needs and no relations.
2. **There is one aggregate of member state:** `GroupTypeRegistry.ComputeGroupStatistics`
   (`GroupTypeRegistry.cs:63-98`). It yields mean wealth, morality, anger and reputation, plus
   the authority and trader ratios.
   - It is private, computed only to classify, and never stored.
   - It has no fear mean.
   - Its defaults for a missing property are wealth 0.5, morality 0.7, anger 0 and
     reputation 0.5 (`:73-76`).
3. **The storylet selector sees only the NPC.**
   - `StoryletSelector` takes only the library (`StoryletSelector.cs:36`).
   - `SelectNext(npc, clock)` (`:66-117`) draws from an inline `new Random(npc.Seed +
     npc.ScheduleStep * 7919)` (`:107`).
   - The static `PassesPreconditions` (`:120-158`) reads `npc.Properties` and `npc.GroupId`
     (`in_group` / `not_in_group`), nothing about the group.
   - Live, one selector serves every cluster (`TaleManager.cs:198, :426, :1384`).
   - The parser keeps only `{min, max}` objects (`StoryletDefinition.cs:319-344`). It drops
     strings and arrays silently, `prepare_arrest`'s `"tags"` among them
     (`escalation.json:129-143`). It reads an unknown key such as `group.size` as an NPC
     property with default 0.5. Neither case is rejected.
4. **Two drivers, one rule set, but the encounter call carries little.**
   - Both the DES (`DesSimulation.cs:274, :410`) and live (`TaleManager.cs:1374, :1527`) call
     `TaleSocialRules.SelectNext` (`TaleSocialRules.cs:65-127`) and
     `ApplyEncounterConditionals`.
   - `ApplyEncounterConditionals(a, b, time, day)` (`:270`) gets neither the location nor the
     interaction type.
   - The DES has both at the call site (`DesSimulation.cs:355-410`).
   - Live loses both earlier: `_tryEncounter` computes the type (`RuntimeSocialEvolver.cs:207-216`),
     but the callback is `Action<NpcSchedule, NpcSchedule, DateTime>` (`:99, :243`) and the
     queue tuple is `(A, B, Time)` (`TaleManager.cs:117, :1490`).
5. **Group identity in the DES.**
   - `CommunityDetector` hands out fresh ids on every run from a never-reset counter
     (`CommunityDetector.cs:50, :189`).
   - It sets every NPC's `GroupId` to −1 before assigning (`:105-107`).
   - The DES detects every 30 days (`DesSimulation.cs:142-148`).
   - So verb-formed groups (`_simSocial`, ids ≥ 100000, `:97`) lose their members' `GroupId`
     at the next detection.
   - `ScenarioExporter` exports only the last detection, ranked by `GroupId`
     (`ScenarioExporter.cs:118-135`).
   - Live re-detection keeps identity through `GroupMatching` (overlap ≥ half,
     `GroupMatching.cs:14-26`) and keeps authored groups (`RuntimeSocialEvolver.cs:296-320`).
     The DES does neither.
6. **Hangouts exist only live.**
   - `TaleManager` computes a group's hangout lazily, as the members' most common first social
     venue (`TaleManager.cs:1955-1985`).
   - The DES's `ResolveSocialVenue` ignores groups and cycles `ScheduleStep % Count`
     (`DesSimulation.cs:489-494`), so in the bake, members meet at a hangout only by chance.
7. **Inter-group trust is a metric only.** `SocialMetricsCalculator.Compute` returns
   `InterGroupTrust` per pair (`SocialMetrics.cs:413-446`), and nothing in play reads it. No
   tension, alliance or territory exists.
8. **Claims match role and request type only, and lead nowhere in particular.**
   - `ClaimRequests` tests `claim_trigger.request_type` and `role_match`
     (`TaleSocialRules.cs:179-186, :220-235`); first encounter wins, wherever the claimer
     happens to meet someone.
   - A claim only sets an interrupt (`:190-199`); the claim storylet resolves its own `location`.
     Nothing reads the request's `LocationId` (`InteractionRequest.cs:14`).
   - The rules hold no NPC lookup (`:30-58`), so they cannot see the requester's group
     (`InteractionRequest.RequesterId`, `:12`).
   - At each day boundary, `ResolveDaily` resolves **every** unclaimed request abstractly if
     any role can (`fulfillableRequestTypes`, `DesSimulation.cs:414-426`,
     `TaleSocialRules.cs:343-347`), whatever its age. It only emits `request_fulfilled`; it does
     not set `ClaimerId` (`:355-359`), so the request stays open until its timeout
     (`InteractionPool.cs:151-159`).
   - `protection` is not in authority's list (`models/nogame.roles.json:18-22`).
   - `territory_claim` emits a request nobody claims.
9. **`postconditions_if` tests the encounter partner, whoever it is.**
   `ApplyConditionalPostconditions` tests `target_*` against that partner
   (`StoryletSelector.cs:362-366`). There is no condition on the partner's group
   (`StoryletDefinition.cs:464-468`).
10. **Location references are an enum.** An unknown `location` maps to `Current`
    (`StoryletDefinition.cs:127`); both resolvers switch on the enum (`DesSimulation.cs:470-481`,
    `TaleManager.cs:1893-1900`).
11. **The escalation content** (`models/tale/escalation.json`) gates on `in_group` only and
    never looks at another group. `prepare_arrest`'s only precondition is the dropped `tags`, so
    it is **already** selected routinely. Its `interrupt_priority: 9` interrupts others only
    through `postconditions_if`, which it lacks (`TaleSocialRules.cs:270-328`).
12. **Entangled waits for S4.** `PlayerStandingLevel.Measure` always passes `RivalGroups = 0`
    (`PlayerStandingLevel.cs:79-81, :125`). Entangled needs at least 2 rival groups to enter
    (`:47-49, :141-144`).
13. **The bake.**
    - `ScenarioCompiler` simulates 365 days on synthetic NPCs (`ScenarioCompiler.cs:35, :84-94`).
    - `ScenarioGroup{Rank, Type, MemberRanks}` is seeded by `_buildGroupTable`
      (`TaleManager.cs:602-652`).
    - The `sc-` hash covers only (category, index, seed) (`Tooling/Cmdline/GameConfig.cs:106-114`).
      Chushi re-bakes when a source file is newer or the `scenarioStamp` changes
      (`Chushi/ConsoleMain.cs:318-324`).
    - Nothing reads `ScenarioExporter.Version` (`:26`).
    - The S0 finding: the bake shapes only 5–6 % of a capped cluster (roadmap §S0).
14. **CPU.** `TickEncounters` measured p99 2.24 ms on Ufyo with gossip (KAR-497), with a noise
    band about as wide as the effect. KAR-488/489 judged by slice mean instead.

## 2. Approach

**Group state is derived, not simulated separately.** A group's needs are the means of its
members' properties; its relations accumulate from what its members do. The existing drivers
refresh both at their existing cadences. No new tick is added.

### 2.1 Group aggregates (needs)

A pure `GroupAggregates.Compute(IEnumerable<NpcSchedule>)` returns, per
`(ClusterIndex, GroupId)`:
- `size`;
- `wealth_mean`, `fear_mean`, `anger_mean` and `morality_mean`, with the defaults of finding 2;
- the authority and trader ratios.

It groups NPCs by `GroupId`, so it reads neither group table. `GroupTypeRegistry` classifies
from it with unchanged defaults, skipping members it cannot find as today
(`GroupTypeRegistry.cs:69-71`). That way there is one aggregation, and classification gives the
same result as before.

Refresh points:
- **DES:** once per game day, after `ResolveDaily`, and after each detection.
- **Live:** at the end of each re-detection (every 2 game hours per cluster), and when a cluster
  is populated.

A group verb changes membership between refreshes, so the aggregate can be stale by that long.
That is accepted, and the tests say so.

### 2.2 Group preconditions

Storylet preconditions gain a `group.` namespace, read from the NPC's group:

```json
"preconditions": { "in_group": {}, "group.wealth_mean": { "max": 0.3 }, "group.type": "criminal" }
```

- **Ranges:** `group.size`, `group.wealth_mean`, `group.fear_mean`, `group.anger_mean`,
  `group.morality_mean`, `group.tension_max` (§2.3).
- **String:** `group.type`. The parser gains string values for this key.
- **Presence:** `group.has_rival`, like `in_group`.
- An NPC without a group fails every `group.*` gate.

**How the view reaches the selector** (finding 3):
- `IGroupView` is keyed by `(npc.ClusterIndex, npc.GroupId)`, because one selector serves every
  cluster.
- `SelectNext(npc, clock, view)` and `PassesPreconditions(..., view)` take it as a parameter.
- `TaleSocialRules` holds the view and passes it down: the DES gives its own, live gives
  `TaleManager`'s. `ApplyConditionalPostconditions` (static) takes it as a parameter too.
- Beside the view, the rules get an NPC lookup, `Func<int, NpcSchedule>` (DES `_npcs`, live
  `_schedules`), so claim matching can read the requester's group (finding 8).
- Called without a view, every `group.*` gate fails. Tests and old callers keep working.

**Load errors** (D6):
- an unknown `group.*` key;
- an array value;
- an unknown `location`.

### 2.3 Relations between groups

Per cluster, a `GroupRelations` table holds `Tension` (0..1) and `Affinity` (0..1) for each
unordered pair of group ids.

- **The encounter call is widened** (finding 4) to
  `ApplyEncounterConditionals(a, b, time, day, locationId, interactionType)`. The DES passes what
  it has. Live threads `TickEncounters`' bucket location into `_tryEncounter`
  (`RuntimeSocialEvolver.cs:195-197`, which has no location parameter today), then through its
  callback and the queue tuple. The TALE harness's call (`TestRunner/BehaviorBugfixTests.cs:592`)
  is updated with it.
- **Where relations grow:** in that call, when the two NPCs belong to **different groups** and
  meet on **contested ground**, meaning a venue that is the hangout of either group.
- **Which way:** an interaction whose trust delta is below zero is hostile and raises tension;
  one above zero raises affinity. Both drivers read the delta through
  `InteractionTypeRegistry.GetTrustDelta`, so they agree.
- **How much:** the amount is scaled by a **type-pair factor** in `models/nogame.group-types.json`:
  - criminal × patrol_unit: hostile;
  - criminal × trade: predatory;
  - same-type pairs: neutral.
- **Decay:** both values decay daily toward zero, with a half-life of a few game days.
- **Rival** means `Tension ≥ 0.5`; **allied** means `Affinity ≥ 0.5` and `Tension < 0.2`.
  - `group.tension_max` is the group's highest tension.
  - `group.has_rival` means that maximum is at least 0.5.
  - `IGroupView.TopRival` names the rival with the highest tension; ties go to the lower id.
- **Hangouts in the DES** (finding 6): the hangout rule moves into a shared pure function. The
  DES's `ResolveSocialVenue` then **prefers the group's hangout** on a group member's social
  stay, the way live does (`TaleManager.cs:1937-1941`). Without that, contested ground would
  occur in the bake only by chance.
- **Group identity in the DES** (finding 5): the 30-day detection gets the live treatment.
  - New rosters are matched to the previous ones with `GroupMatching` and keep their ids.
  - Authored (verb-formed) groups survive detection, as in `RuntimeSocialEvolver.Redetect`.
  - Relations survive with their groups; a dissolved group's relations are dropped.
  - This **changes the bake** (export ranks follow the ids; finding 13), which is why §5 D4
    places the bake change in S4-b.

No new draw is taken from the DES `_rng`. Every new decision is deterministic in state.

### 2.4 Group storylets: content and the mechanics they need

The content builds on S2b's requests, claims, interrupts and `postconditions_if`. Three small
mechanics are new (findings 8–10):

- **`claim_trigger.group_match`:**
  - `"other"`: the claimer is not in the emitter's group;
  - `"rival"`: the claimer's group is a rival of the emitter's;
  - `"type:<t>"`: the claimer's group has type t.
- **`claim_trigger.min_age_minutes`:** the request must be at least this old. Two claimers of one
  request type can then take turns ("police first").
- **`target_group`** on a `postconditions_if` branch: `"rival"` or `"other"`. The branch counts
  only when the partner belongs to such a group.

Plus two new location references, each a new `StoryletLocationType` member resolved by both
resolvers:
- **`rival_hangout`**, through the view. It fails the feasibility gate when the group has no
  rival, or the rival has no hangout.
- **`request_location`**: the location of the request the NPC just claimed. A claim records the
  request's `LocationId` on the schedule beside the pending interrupt (both drivers), and every
  `SetInterrupt`/`ClearInterrupt` clears it, so it is valid only for the storylet that claimed
  (an escalation may replace a pending claim, `TaleSocialRules.cs:292, :319`). Without one the
  reference falls back to `current`. Without it a claimer would act wherever it happened to
  meet someone (finding 8).

| Storylet | Who | Gate | Effect |
|---|---|---|---|
| `raid_rival` | drifter | `group.type: criminal`, `group.has_rival`, `group.wealth_mean ≤ 0.35` | goes to `rival_hangout`. Its `postconditions_if` with `target_group: rival` on `target_fear`: `collect_spoils` (wealth +) or `driven_off` (anger +). Emits a `threat` request there, answered by S2b's `flee_from_threat` |
| `seek_protection` | merchant, worker | `group.type: trade`, `group.fear_mean ≥ 0.5` | emits `protection` at the group's hangout |
| `answer_protection` | authority | claim `protection` | goes to `request_location` and patrols there (`establish_patrol`'s effects) |
| `offer_protection` | drifter | claim `protection`, `group_match: type:criminal`, `min_age_minutes: 60` | goes to `request_location`; continues as `demand_protection`. Criminals may step in only once the request is an hour old |
| `defend_territory` (exists) | drifter | adds `group.has_rival` | claims `territory_claim` with `group_match: other`, so the request finally has a claimer |
| `leave_gang` (exists) | drifter, worker | an alternative gate: `group.fear_mean ≥ 0.6` and `group.tension_max ≥ 0.5` | members leave a group at war |
| `make_peace` | any group member | `group.tension_max ≥ 0.5`, `group.anger_mean ≤ 0.3` | goes to `rival_hangout`; tension falls and affinity rises with the partner's group (`target_group: rival`) |

- **`ResolveDaily` and `protection`** (§5 D7): adding `protection` to authority's
  `fulfillableRequestTypes` lets an unanswered request also resolve abstractly at a day boundary
  ("the police came by"). That is a **parallel outcome, not a gate**: it does not close the
  request, so criminals can still claim it within its timeout. `protection` gets a timeout of
  6 game hours, so it meets at most one boundary.
- **New interaction ids** `raid` and `peace_talk` go into `nogame.interactions.json`. They are
  NPC–NPC types; `PlayerInteractions` is not affected.

### 2.5 In the bake

- The DES runs §2.1–2.4 unchanged.
- `ScenarioExporter` exports the DES's **reconciled group table** (detected and authored
  groups, after S4-b) instead of `LastGroupDetection` alone (`ScenarioExporter.cs:120-135`), and
  the relations between those groups, as `ScenarioRelation{RankA, RankB, Tension, Affinity}`.
  `_buildGroupTable` seeds them along with the groups; authored groups arrive with
  `Authored = true`, so live re-detection keeps them as it keeps groups formed live.
- Re-baking is triggered by bumping the **`scenarioStamp`** (finding 13; `ScenarioExporter.Version`
  is read by nothing). Chushi is published first.
- Since the bake shapes only 5–6 % of a capped cluster, **live is where most relations grow**:
  the Tier-3 background tick (S0) runs the same rules.
- The "large" scenario category stays off (§5 D3), unless S4-d finds that a fresh cluster lacks
  tension.

### 2.6 What the player sees

- **Standing:** `PlayerStandingLevel.RivalGroups` counts the groups the player stands
  "connected" with that are rivals of another group the player also has standing with. That
  makes entangled reachable.
- **Dialogue:** the props `npc.group_rival_name` and `npc.group_at_war`, plus a handful of lines
  in the drifter, worker, merchant and generic scripts ("Stay away from the Rusted Syndicate's
  bar.").
- **Debug:**
  - the TALE panel lists relations;
  - the overlay shows a group's top rival;
  - S0's metrics gain `rival_pairs`, `allied_pairs` and `mean_tension`.
- **Not in S4:** NPCs attacking the player (S4b), and the player taking sides as a request (D5).

## 3. Work packages and order

| WP | Content | Bake | Depends on |
|---|---|---|---|
| **S4-a** | `GroupAggregates` with classification parity; `IGroupView` and the NPC lookup passed through the rules and the selector; `group.*` preconditions with the string form for `group.type`; load errors (D6). Pure, xUnit. | unchanged (no content reads it) | — |
| **S4-b** | The widened encounter call (both drivers); `GroupRelations`, with save/load in `ClusterSocialState`, growth, decay and type-pair factors; the shared hangout function and the DES hangout preference; DES detection with `GroupMatching` and authored-group survival. The CPU measurement. | **changes** (D4) | a |
| **S4-c** | The mechanics `group_match`, `min_age_minutes`, `target_group`, `rival_hangout` and `request_location`; the content (§2.4); `protection` for authority (D7); `raid` and `peace_talk`; the re-bake. **Measurement gate** (§6). | changes | a, b |
| **S4-d** | The reconciled group table and its relations in the scenario export and import, seeded at populate; the `scenarioStamp` bump; the fresh-cluster measurement. | changes | c |
| **S4-e** | Player side: `RivalGroups`, dialogue, panel, overlay, metrics. Acceptance. Docs. | unchanged | c (d for the fresh-cluster part) |

New files are added to `JoyceCode/JoyceCode.projitems` by hand. Traces go under `Dc.TaleSocial`.

## 4. Save and cost

- **Save.** `ClusterSocialState.ToJson`/`FromJson` (`ClusterSocialState.cs:138-257`) gain
  `relations: [{a, b, tension, affinity}]`. An older save loads with no relations; there is no
  migration. Aggregates are recomputed on load, not saved.
- **Cost.**
  - Aggregates: one pass over a cluster's NPCs every 2 game hours.
  - Relations: a group lookup, two hangout lookups and one dictionary update per encounter
    between members of different groups.
  - Gate (finding 14): S4-b re-runs KAR-488's Ufyo measurement and **judges the slice mean**, as
    KAR-488/489 did. It must not rise by more than 10 %. The p99 is recorded but does not gate.

## 5. Decisions (owner)

- **D1 — Where tension comes from.** **Decided (owner, 2026-12-01): as recommended.** Recommended: from encounters on contested ground (either
  group's hangout). The encounter's trust delta gives the sign, and a type-pair factor the size.
  - The alternative is type pairs alone (every criminal group is the patrol's rival). It is
    simpler, but nothing the groups do would matter.
  - This departs from the roadmap's "aggregate trust between groups": `InterGroupTrust` stays a
    metric. The roadmap's §S4 will record that.
- **D2 — The first consequences.** **Decided (owner, 2026-12-01), together with D3–D7: as
  recommended.** Recommended: raids between rivals, trade groups seeking
  protection, members leaving a group at war, and peace talks. Alliances appear only as a
  reading; there are no alliance storylets yet.
- **D3 — The "large" scenario category stays off.** Recommended. S4-d measures whether a fresh
  cluster has tension.
- **D4 — The bake changes, deliberately, from S4-b on.** These steps change it: the DES identity
  and hangout changes (S4-b), the content (S4-c) and the export format (S4-d). Before and after
  each, the change is checked by re-baking and diffing `sc-*`, the S2b method.
  `ScenarioCompilerTests` compares two runs of the same code and cannot detect a change. S4-a
  and S4-e leave the bake byte-identical, and that is checked the same way.
- **D5 — The player is not yet asked to take sides.** S4 shows rivalries (dialogue, standing
  level). The request type comes later (S5, or a trust-gated S3-style type).
- **D6 — Silent precondition mistakes become load errors:** unknown `group.*` keys, array
  values, unknown locations. `prepare_arrest`'s `"tags": ["evidence_found"]` has never worked,
  and the storylet is already selected routinely (finding 11).
  - Recommended: **delete the dead key**. Behaviour does not change.
  - If you want arrests to follow evidence, that is content work for later: make the storylet
    reachable only through `storylet_next` from `investigate_complaint`, plus a "forced only"
    flag like the claim-trigger exclusion (`StoryletSelector.cs:83-89`).
- **D7 — Police first, then criminals.** Authority may claim a `protection` request at once;
  criminals only once it is 60 minutes old. `protection` also joins authority's
  `fulfillableRequestTypes`, so a request nobody answers still counts as "the police came by" at
  a day boundary, alongside, not instead of, a later criminal claim. Timeout 6 game hours.
  Recommended. (The alternative, `ResolveDaily` closing the request, changes how every request
  type resolves in the bake.)

## 6. Verification

- **S4-a xUnit:**
  - aggregates from hand-built schedules;
  - every `group.*` key passing and failing, including the string `group.type`;
  - an NPC without a group fails every gate, and so does a call without a view;
  - the load errors;
  - `GroupTypeRegistryTests` pass unchanged;
  - re-bake and diff: identical.
- **S4-b xUnit:**
  - the widened call in both drivers delivers the location and the interaction type;
  - tension grows only for different groups on contested ground, signed by trust delta and
    scaled by type pair;
  - decay, and the rival and allied thresholds;
  - DES detection keeps ids and authored groups;
  - relations survive a re-detection and are dropped with a dissolved group;
  - save round trip, and an old save loads;
  - the DES hangout preference;
  - no new `_rng` draw: the bake changes only through state.
  - The CPU measurement (Perf-tagged).
- **S4-c gate** (Perf, by hand; the numbers go into the status fragment). DES, 365 days, 500
  synthetic NPCs:
  - at least 2 rival pairs at day 365;
  - raids happened and moved wealth;
  - at least one `protection` claimed by authority, and at least one by criminals after the hour;
  - members left a group at war;
  - the metrics show the new counters.
  If the gate fails: tune the factors and decay. If contested-ground encounters stay too rare
  even with the hangout preference, count any venue in both groups' `SocialVenueIds` as
  contested.
- **S4-d:** a freshly populated Ufyo (`LiveSocialPerfTests._ufyo()`) starts with at least one
  rival pair, and has more after one game day. If it starts with none, D3 is revisited.
- **S4-e acceptance (the roadmap's done-when):**
  - A TALE scenario script: two seeded groups share a hangout; their members meet there with
    hostile outcomes; tension rises; a raid runs; a member leaves.
  - xUnit for `RivalGroups` and entangled.
  - The owner's check in game: a drifter names a rival group, and the TALE panel shows rival
    pairs in a fresh cluster.
- **Gates:** xUnit (CI filter), the TALE suite, and the bake diff wherever D4 requires it.

### 6.1 As built: S4-c (KAR-518, 2026-12-03)

Measured with Testbed, 500 NPCs × 365 days, after KAR-522 (the DES's groups had withered over a
year; owner, 2026-12-02: fix that first, see its status fragment). Day 365: **40 rival pairs**,
48 groups (17 criminal), 372 grouped; in the year 869 raids, 8,762 protection requests, 9,474
answered by the police, 64 by criminals after the hour, 1,715 members leaving a group at war,
4,276 peace talks. The gate passes. What the measurement changed against §2.4:

- **`raid` and `peace_talk` are not interaction ids.** Interaction types are chosen by condition
  classes on NPC state with number-only parameters, so a storylet-keyed type needed a new
  condition class. Instead a branch's `then` may carry `group_tension` / `group_affinity`, applied
  to the relation of the two groups (`TaleSocialRules._applyBranchToGroups`).
- **`contest_territory` claims with `group_match: rival`, not `other`.** With `other`,
  `territory_claim` (16,000 a year) was claimed 12,000 times and the claimers' crowds made a
  500-NPC year take 31 minutes.
- **Thresholds follow the measured mood:** the society is angry, not afraid (group fear median
  0.12 before the protection loop ran). Protection and leaving at fear ≥ 0.2; peace at tension
  ≥ 0.5, anger ≤ 0.45, fear ≥ 0.15, weight 0.2; raids weight 0.5, +0.05 tension per encounter.
  `seek_protection` keys on fear in any group, not `group.type: trade` - the DES forms no trade
  groups.
- **Relations:** half-life 7 game days (S4-b: 3), affinity grows at a quarter of the trust delta
  (`GroupRelationRules.AffinityScale`; at the full delta it saturated at 1.0).
- **D7 is live only:** the bake's role registries (mirrored in Chushi and TestRunner) carry no
  `fulfillableRequestTypes`, so `ResolveDaily` resolves nothing abstractly in the bake, for any
  request type.
- **Open:** single pairs still reach tension 1.0 (they hold only under continued conflict at a
  7-day half-life; not yet checked for months-long lock-in); group anger is high (median 0.74 on
  day 365). Live CPU is unchanged (Ufyo slice mean 0.25 ms, as master; measured alternately on a
  quiet machine).

### 6.2 As built: S4-d (KAR-519, 2026-12-03)

Every shipped medium scenario carries 5–21 rival pairs; a freshly populated Ufyo starts with 5
(gate: ≥ 1), so D3 holds - the large category stays off. Small scenarios (40–80 NPCs) carry 0–1.
No bake ends with an authored group: detection absorbs the verb-formed ones by day 365.

### 6.3 As built: S4-e (KAR-520, 2026-12-03)

- `PlayerStandingLevel.Measure` counts rival groups: a group the player stands "connected" with
  that has a rival (tension ≥ 0.5) the player also has standing with. One rivalry with both
  sides known gives 2, entangled's enter count.
- Dialogue props `npc.group_rival_name`, `npc.group_at_war`; an `at_war` branch in the generic,
  routine, drifter, worker and merchant scripts, after any offer.
- Debug: the overlay shows "vs g9 Name 0.64"; the TALE panel lists relations; the social metrics
  gain `rival_pairs`, `allied_pairs`, `mean_tension`.
- **Acceptance** is an xUnit test through the live path (`LiveRivalryAcceptanceTests`), as S2b's
  was, not a TALE script: hostile meetings at a hangout make rivals, the aggregates name them, the
  shipped `raid_rival` gate holds, and the player known to both sides counts two rival groups.

## 7. Risks

- **Runaway tension.** Raids raise anger, and anger raises hostile outcomes. Decay and
  `make_peace` damp it. The S4-c gate looks for pairs stuck at 1.0 for months.
- **Churn.** Matched ids should keep relations alive across re-detections; S4-b counts how many
  survive.
- **The bake moves every NPC's history.** This happens from S4-b on. TALE tests that pin
  bake-derived numbers may need re-measuring; that is planned work, not a regression.
- **Shadowing.** New storylets compete with routines for the same NPCs. Priorities follow S2b
  (Nest at ≥ 5, Replace at ≥ 8).

## 8. Not in S4

- NPCs attacking the player (S4b, its own plan).
- The player taking sides (D5).
- Groups across clusters (S6).
- Territory beyond hangouts.
- Alliance storylets (D2).
- Evidence-based arrests (D6).

## 9. Docs to update along the way

- ARCHITECTURE: aggregates, relations, the `group.*` preconditions, the new claim and branch keys.
- REFERENCE: the keys, `rival_hangout`, the type-pair factors, the relation JSON in saves and
  scenarios.
- The roadmap's §S4: what was built, and the D1 deviation.
- The S0 metrics list.
- One status-log fragment per package.

## 10. Review record

**Round 3 (Fable, 2026-12-01): GREEN.** All six round-2 findings resolved and correct against
the code. Two notes worked in: the recorded `request_location` is cleared with every interrupt
change (§2.4); imported authored groups keep `Authored` (§2.5).

**Round 2 (Fable, 2026-12-01): YELLOW (light).** All 13 round-1 findings resolved or, for 4,
rebutted (the reviewer conceded). 6 new, all worked in:
1. D7's "the boundary comes after the hour" was false: `ResolveDaily` resolves at any age and
   does not close the request. → A parallel outcome, timeout 6 h (§2.4, D7, finding 8).
2. "At that location" had no mechanism; claims set only an interrupt. → `request_location`
   (§2.4, finding 8).
3. `group_match` needs the requester's group. → An NPC lookup beside the view (§2.2).
4. Authored groups were not exported. → The reconciled table (§2.5, S4-d).
5. The widened call: the TestRunner caller and `_tryEncounter`'s missing location. → §2.3.
6. Classification parity skips missing members. → §2.1.

**Round 1 (Fable, 2026-12-01): YELLOW.** 13 findings, worked in as follows:

1. The encounter call has neither outcome nor location; `threat` is a request type, not an
   interaction. → The call is widened in both drivers; hostility is a negative trust delta
   (finding 4, §2.3).
2. Matching DES ids changes export ranks, so S4-b is not byte-identical. → The bake changes from
   S4-b on, deliberately (D4).
3. The proposed claimers did not fit role-only claim matching, and "if none comes in time" had
   no mechanism. → `group_match` and `min_age_minutes` added as new mechanics; `protection` for
   authority (D7); "not new mechanics" dropped (finding 8, §2.4).
4. D6 "drop `tags`" would recreate KAR-477. → **Checked and not adopted:** the parser already
   drops `tags`, so `prepare_arrest` is already routine. Its priority 9 interrupts only through
   `postconditions_if`, which it lacks. Deleting the key changes nothing. Gating arrests on
   evidence is listed as later content (finding 11, D6).
5. Verb groups lose `GroupId` at DES detection and are not exported. → The DES keeps authored
   groups, as live does (finding 5, §2.3).
6. `rival_hangout` needs an enum member and both resolvers. → §2.4, plus a load error for unknown
   locations (finding 10).
7. `postconditions_if` fires on any partner. → `target_group` on branches (finding 9, §2.4).
8. How the view reaches the selector was misdescribed: the RNG is inline, there is one selector
   for all clusters, and string values are dropped. → §2.2.
9. Gates: `ScenarioCompilerTests` cannot detect a change → re-bake and diff (D4). A p99 delta of
   0.1 ms is below the noise → slice mean (§4). Re-baking needs the `scenarioStamp` → §2.5.
10. Classification parity needs the same defaults. → §2.1.
11. The DES has no hangout bias. → The shared hangout preference, with a fallback in the gate
    (§2.3, §6).
12. Wording: detector ids are fresh per run, not "from 1". → Finding 5.
13. Record the departure from "aggregate trust between groups". → D1, §9.
