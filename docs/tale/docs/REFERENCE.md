# TALE Reference — Shared Concepts

> **Status:** living reference · **Last updated:** 2026-10-18 (KAR-431: storylet format, roles and persistence rewritten from the code)

Read this file alongside any phase file. It defines the concepts the phases share and
describes the system **as shipped**; where a phase doc says otherwise, this file and
[ARCHITECTURE.md](ARCHITECTURE.md) win.

---

## Base Entity Properties

Every NPC gets a flat `Dictionary<string, float>` (range 0.0–1.0). No class hierarchy.

| Category | Properties |
|----------|-----------|
| **Emotional** | `anger`, `fear`, `trust`, `happiness` |
| **Physical** | `health`, `fatigue`, `hunger` |
| **Social** | `wealth`, `reputation`, `morality` |

`morality` (0.0–1.0, default ~0.6–0.8) represents how far an NPC will go before resorting to illegitimate means. In `DesSimulation` it drifts down by `(desperation − 0.4) · 0.03` per step while desperation exceeds 0.4 and recovers by 0.003 while desperation is below 0.2; social contact plays no part. The live game (`TaleManager`) applies no drift, so morality changes there only through postconditions.

Specific roles may add entries (e.g., `inventory_stress` for merchants). Trust is per-relationship (`NpcSchedule.Trust`, keyed by NPC id; -1 is the player), not global — the base `trust` property is a default/average.

---

## Storylet Format

A storylet is one entry of a JSON array in `models/tale/*.json` (role and theme files;
request and claim storylets live there too). It says **where** the
NPC goes, **how long** it stays, **when** it may be chosen, and **what it changes**.
There is no verb: the game turns every storylet into a travel phase (`GoToStrategyPart`)
followed by an activity phase (`StayAtStrategyPart`) in `TaleEntityStrategy`.
Parsing is in `StoryletLibrary.ParseStorylet` (`JoyceCode/engine/tale/StoryletDefinition.cs`).

A real entry (`models/tale/worker.json`):

```json
{
  "id": "lunch_break",
  "name": "Lunch Break",
  "roles": ["worker"],
  "time_of_day": { "min": "11:00", "max": "14:00" },
  "preconditions": { "hunger": { "min": 0.4 } },
  "postconditions": { "hunger": "-0.55", "wealth": "-0.03" },
  "location": "nearest_shop_Eat",
  "duration_minutes": 25,
  "weight": 2.5,
  "tags": ["routine", "eating"],
  "conversation_script": "tale.lunch_break"
}
```

### Selection keys

| Key | Meaning |
|-----|---------|
| `id` (required), `name` | Identity. `wander` and `rest` must exist: they are the day and night fallbacks. |
| `roles` | Roles that may pick it; empty or absent = every role. |
| `weight` | Weighted-random weight (default 1.0). |
| `time_of_day` | **Top level**, `{ "min": "HH:MM", "max": "HH:MM" }`. A `time_of_day` inside `preconditions` is ignored. |
| `preconditions` | Property ranges, `{ "<property>": { "min": x, "max": y } }`, plus three special keys: `desperation_min` (number; desperation = `0.4·hunger + 0.3·(1−wealth) + 0.2·anger + 0.1·(1−health)`, `StoryletSelector.ComputeDesperation`), `morality_max` (number), and `in_group` / `not_in_group` (`{}`; tests `NpcSchedule.GroupId`). **Group preconditions** (S4-a) test the NPC's group, read from its members (`GroupAggregates`): ranges `group.size`, `group.wealth_mean`, `group.fear_mean`, `group.anger_mean`, `group.morality_mean`, `group.tension_max` (0 until S4-b); `group.type` (a string, e.g. `"criminal"`); `group.has_rival` (`{}`, tension ≥ 0.5). An NPC without a group fails every `group.*` gate. **Load errors:** an unknown `group.*` key, and any value other than an object (except `desperation_min`/`morality_max` numbers and `group.type`), fail the whole file with its reason in the log. |
| `location` | Where the NPC goes: `home`, `workplace`, `social_venue`, `nearest_shop_Eat`, `random_street` or `street_segment` (both = a street location), `current` (default: stay). `rival_hangout` (the hangout of the group's top rival; S4-c) and `request_location` (where the claimed request was made; S4-c). Anything else is a load error (S4-a; it used to be treated as `current`). A grouped NPC's `social_venue` resolves to its group's hangout (Phase E5). |
| `duration_minutes`, or `duration_minutes_min` + `duration_minutes_max` | How long the activity lasts. |
| `tags` | Free labels; they also choose the conversation script (`tale.tag.<tag>`). |

### Effect keys

| Key | Meaning |
|-----|---------|
| `postconditions` | String-valued entries change the NPC's own properties when the storylet completes: `"+0.1"` / `"-0.1"` add, `"=0.5"` sets (`StoryletSelector.ApplyPostconditions`). Hunger rises in the background unless the storylet changes it. |
| `postconditions.group` | `"form"`, `"join"` or `"leave"` — a group verb, run by `GroupActions` (Phase E4). |
| `postconditions.request` | `{ type, location, urgency, timeout_minutes, variable_key }` — emit a request into the `InteractionPool`. |
| `claim_trigger` | `{ request_type, role_match, interrupt_scope, group_match, min_age_minutes }` — the storylet is the answer to such a request. `group_match` (S4-c): `"other"` (the claimer is in a group, not the requester's), `"rival"` (the claimer's group is the requester's group's top rival), `"type:<t>"`; `min_age_minutes`: the request must be that old. The claim storylet's `location: "request_location"` goes where the request was made. It runs only when an NPC claims one (as an interrupt with `interrupt_scope`, default `nest`), never by ordinary selection (KAR-477). |
| `postconditions_if` | Ordered branches `{ condition, then, storylet_next }`, evaluated when two NPCs meet. Keys prefixed `target_` test or change the *other* NPC; the first matching branch applies, and its `storylet_next` becomes the NPC's next storylet. S4-c: `condition.target_group` `"rival"` / `"other"` tests the partner's group; `then.group_tension` / `group_affinity` (`"-0.1"`) change the relation between the two groups. |
| `interrupt_priority` | Integer. When two NPCs meet, a storylet with priority ≥ 5 interrupts the other NPC's lower-priority storylet: priority ≥ 8 replaces it, otherwise it nests (paused, then resumed from the `ArcStack`). |
| `conversation_script` | Narration script used when the player talks to the NPC during this storylet (Phase C2); otherwise the script is resolved by storylet id, tag, role, then `tale.generic`. |

Parsed but not used by any shipped storylet or code path: `location_type` (stored, never
read), `wait_edge` (`signal_type`, `request_id`, `timeout_minutes`, `fallback_storylet`;
stored, never read).

### Where each key takes effect

The live game (`TaleManager.AdvanceNpc`) selects storylets, applies plain postconditions
and group verbs, and resolves locations. **Requests, claims, `postconditions_if` and
interrupts run only in `DesSimulation`** — the scenario bake, the TALE test suite and the
Testbed. In the live game, NPC–NPC encounters only change trust (`RuntimeSocialEvolver`,
Phase E3).

---

## Interaction Primitives

NPC-NPC communication via a shared interaction pool (cluster-scoped):

| Primitive | DSL Location | Meaning |
|-----------|-------------|---------|
| **Request** | Postcondition | Emit a typed request into the pool |
| **Claim** | `claim_trigger` | Pick up a matching request from the pool |
| **Signal** | (automatic) | `DesSimulation` emits `request_fulfilled` when the claimer meets the requester, or resolves it abstractly |

Flow: NPC A emits request → NPC B claims it → NPC B fulfils → a signal marks the request
fulfilled. The planned **Wait** edge (`wait_edge`) is parsed but never evaluated. The pool
exists only in `DesSimulation` (see above).

---

## Player Interactions (S1-b)

Optional `player` block on an entry of `models/nogame.interactions.json`; applies only to
the NPC when the player is the other side (`engine.tale.PlayerInteractionSpec`).

| Key | Meaning | Default |
|-----|---------|---------|
| `trustDelta` | change of `Trust[-1]`; replaces the type's NPC–NPC `trustDelta`; positive values are flattened by `(1 − trust)` | 0 |
| `targetProperties` | added to the NPC's properties, clamped to [0, 1] | none |
| `targetFact` | sets `player_fact.<name>` = 1 | none |
| `cooldownMinutes` | game minutes during which repeats are scaled | none (no rate limit) |
| `repeatScale` | the n-th repeat inside the cooldown is scaled by `repeatScale^n`; 0 drops it | 1 |
| `wealthPerCash` | wealth added per unit of cash paid (never rate-limited) | 0 |
| `witness.factor` | witness's trust change as a share of the victim's | — |
| `witness.radius` | metres; strength falls from 1 at the event to 0.5 at the radius; × 1.5 for the victim's groupmates | — |
| `witness.maxCount` | nearest witnesses that count | 8 |
| `witness.fact` | sets `player_fact.<name>` = 1 on the witness | none |
| `witness.properties` | added to the witness's properties, scaled like the trust change | none |
| `witness.lineOfSight` | only witnesses with a clear line of sight count (S1-d) | true |

Shipped (first guesses, to tune): `chat` +0.02 (60 min, ×0.25); `help` +0.4 (12 h, ×0.3,
`helped_me`); `assault` −0.25, fear +0.25, anger +0.15 (3 min, ×0; witnesses 25 m, 0.35);
`run_over` −0.45, fear +0.35, anger +0.25, health −0.3 (3 min, ×0; witnesses 40 m, 0.4);
`pay` +0.06 and `bribe` +0.04, morality −0.02 (a game day, ×0; wealth 0.002 per cash);
`drive` +0.08. A known type without a block applies its NPC–NPC `trustDelta` to the player,
without cooldown. Chushi's and TestRunner's hard-coded registries have no player blocks.

## Conversation Actions (S1-c)

Narration events a TALE conversation script can raise (`"events": [{ "type": … }]`); they act
on the conversation's NPC, on the logical thread, and the script waits for them, so later
nodes see `npc.trust_player`, `npc.wealth` and `player.cash` updated.

| Event | Params | Effect |
|-------|--------|--------|
| `tale.npc.remember` | `fact` | sets `player_fact.<fact>` = 1 |
| `tale.interact` | `id` | applies the interaction type `id` (its player block) |
| `tale.pay` | `amount`, `id` = `pay` (default) or `bribe` | if `GameState.Cash` ≥ `amount`: subtracts it, applies `id` with that cash |
| `tale.request.accept` | `request` (must match the offer) | (S3-b) accepts the NPC's offer and starts the request quest |
| `tale.request.decline` | — | (S3-b) the NPC does not ask again for 120 game minutes |

A conversation that ends naturally applies `chat`, unless the script raised `tale.interact`
or a successful `tale.pay`, or the player hit or rammed the partner (the dialogue then closes
at once, and a hit applies `assault`). Another script ending, such as a quest narration
started from the dialogue, applies nothing. Props: `player.cash` (choice conditions, e.g.
`props.player.cash >= 20`), `npc.player_fact.<fact>`, and (S1-e) `npc.group_standing` (the
NPC's group's standing with the player, −1…1, 0 when ungrouped) and `npc.group_known` (other
members who know the player); (S4-e) `npc.group_rival_name` (the NPC's group's top rival, "" without one) and `npc.group_at_war` (`true` when the two are rivals, tension ≥ 0.5); (S1-f) `player.standing` (`anonymous`, `recognised`,
`connected`, `entangled`) and `player.standing_rank` (0–3), the player's level in the
conversation NPC's cluster; (S2-c) `npc.heard_player` (what the NPC has heard of the player,
−1…1, 0 without hearsay), `npc.heard_weight` (how firmly, 0…1, faded to the game time) and
`npc.heard_<fact>` (0/1, for `hurt_someone`, `ran_someone_over`, `helped_someone`,
`pays_people`). All are set for every NPC and reset to 0 by `ClearNpcProps`. (S3-b)
`npc.offer.type` (`food_delivery`, `lift_home` or empty) and `npc.offer.pickup` (how the NPC
names the pickup, e.g. "the diner") — what the NPC would ask, reset to empty — and
`player.has_delivery` (`'true'` while a request quest runs; then nobody asks). (S5-d)
`npc.name` and `npc.first_name` (the NPC's generated name; every role script's `entry` and
`tale.generic`'s says "I'm {first_name}." while `npc.met_player` is `'false'`), and
`npc.rumour.kind` (`pressure`, `unclaimed`, `war` or empty), `npc.rumour.subject` (whom the
rumour is about: a person the player knows by name, or a group), `npc.rumour.place` (a place
phrase, e.g. "down at the bar a few streets north") and `npc.rumour.group` (the aggressor's or
the rival's group; "some people" when an aggressor has none). All are reset to empty. (S5-e)
`npc.offer.rival_name` (the group a take-sides ask is against, else empty) and
`npc.offer.amount` (the cash a paid ask asks for, else 0).

## Player Requests (S3)

`models/nogame.player-requests.json`, keyed by request type, in offer order
(`engine.tale.PlayerRequestDefinition`):

| Key | Meaning |
|-----|---------|
| `kind` | `low_stakes` (anyone), `trust_gated` (S3-d, with `gate`) or `take_sides` (S5-e: the NPC's group is at war, the player is Entangled and liked by the rival; with `gate`; asked before any other type) |
| `amount` | (`take_sides`, no `quest`) the cash the ask is paid with, in the conversation (`tale.side.pay`) |
| `seen_at_delivery` | (`take_sides`) rival members who see the player at the delivery point (25 m, line of sight) find out at once |
| `need.roles` | roles that have the need; none: any |
| `need.properties` | `{ "<property>": { "min": …, "max": … } }` on the NPC's current state; an NPC in a storylet that lowers a `min` property (eating) does not ask |
| `need.in_transit` | only an NPC on its way somewhere |
| `need.desperation` | `{ "min": … }` on the computed desperation (hunger, wealth, anger, health) |
| `gate.trust_min`, `gate.group_standing_min` | (`trust_gated`) the NPC asks only if it trusts the player that much, or its group's standing is that high |
| `quest` | the quest kind (`delivery`, `lift`) |
| `pickup.location` | a SpatialModel location type searched from the requester's home (food shops are `social_venue`), `requester` (where it stands), or (`take_sides`) `rival_hangout` or `rival_member` (a fight's target, followed) |
| `pickup.shop_type`, `pickup.phrase` | shop type filter; how the NPC names the place |
| `deliver_to` | `home`, or `hangout_or_bar`: the group's hangout, else the nearest "Drink" social venue, at least `deliver_min_distance` (150 m) from the pickup; (`take_sides`) `rival_hangout` or `own_hangout`, as far |
| `deadline_game_minutes` | after acceptance |
| `on_success`, `on_fail`, `on_decline` | `interaction` applied to the requester, `requester_properties` added (clamped), `favour`; (`take_sides`) `rival_properties` / `own_properties` added to every member of the rival / own group, `tension` to the pair, and `asker_interrupt`: a storylet the asker starts next if its role may |

Shipped: `help_request` (trust-gated: workers and drifters with desperation ≥ 0.5, trust ≥ 0.3
or group standing ≥ 0.15; a lift to the hangout or a bar, 90 min, `help`, anger −0.2, favour;
declining applies `refused_me` −0.08 and sets `player_fact.favour_refused`), `food_delivery` (hunger ≥ 0.35, diner, 180 min, `help`, hunger −0.5, favour; fail
`let_down`) and `lift_home` (walking, fatigue ≥ 0.4, 90 min, `help`, fatigue −0.2, favour).
S5-e: `side_pay` (take-sides, trust ≥ 0.3 or group standing ≥ 0.15, 60 cash through `fund_war`
+0.2; the rival's members fear +0.1, the own group's −0.05, tension +0.1; favour; declining as
`help_request`'s; once a group asked, accepted or declined, none of its members asks again that
game day). S5-e2: `side_drive` (drifters: a lift to the rival's hangout, 90 min, `help`, the same war effects,
then the raider raids - `raid_rival`; seen at the drop-off, the deed is out) and `side_inform` (any
role: a look at the rival's hangout, then the own group's, 120 min, `help`, war effects, a raid if
the role has it). S5-e3: `side_fight` (any role: teach a named rival member a lesson - a punch or a
fight won - within 180 min; `help`, the rival fear +0.05; props `npc.offer.target_name`,
`npc.offer.target_place`; a target that is gone lapses the quest without outcome). S5-e1b: paying (or any take-sides favour) leaves a secret with the group (`player_fact.sided_day` on the asker);
it leaks to the rival when members of the two meet at war (`LeakChance` 0.5, within 7 days), and
then every rival member who knows the player gets `sided_against_us` (−0.25, anger +0.1, fact
`sided_against_us`, 1440 min; heard as `takes_sides`; a grudge while trust < 0.30). New
player-only interaction ids: `fund_war` (+0.2, 1440 min, `wealthPerCash`, a payment
like `pay`, fact `funded_war`, never retold), `refused_me` (−0.08), `encourage` (+0.03, 60 min, ×0.25 — the desperate merchant's
"put in a word") and `let_down` (−0.05, `let_me_down`).

## NPC Roles

Roles decide which storylets an NPC may pick and when it wakes. They are defined in
`models/nogame.roles.json` (13 roles), loaded into `RoleRegistry`, with
`BaseWakeHour`, `FulfillableRequestTypes` (which requests a role can claim) and a model
pool (Phase 8).

**Population draws 8 roles** — `worker`, `merchant`, `socialite`, `drifter`,
`authority`, `nightworker`, `hustler`, `reveler` — from a hard-coded list and weights in
`TalePopulationGenerator` (0.30 / 0.13 / 0.15 / 0.12 / 0.10 / 0.08 / 0.07 / 0.05),
shifted towards merchant, authority, hustler and reveler in downtown clusters.

The 5 Phase 8 occupations — `factory_worker`, `factory_worker_eve`,
`factory_worker_night`, `office_worker`, `service_worker` — are defined in the registry
with storylet files and model pools, **but no generator assigns them**: the registry's
`DefaultWeight` / `PickRoleFromWeights` are unused.

Storylets per role live in `models/tale/<role>.json`; `universal.json`,
`desperation.json` and `escalation.json` cut across roles. A role is a starting point,
not a cage: a desperate NPC with low morality reaches criminal storylets through
`desperation_min` / `morality_max`.

---

## Simulation Tiers

From `design/NPC_STORIES.md`:

| Tier | Range | Simulation | Cost |
|------|-------|------------|------|
| 1 — Visible | ~150m | Full rendering, animation, physics | Dozens |
| 2 — Simulated | Active fragment set (~1.2km) | ECS entities, strategies, per-frame behavior | Hundreds |
| 3 — Background | Rest of world | DES: schedule state + location pointer, no per-frame ticking | Near-zero |

The DES built in Phase 0 IS the Tier 3 system. Same code runs in testbed and production game.

### Tier Transitions

- **3 → 2 → 1 (materialization):** `SpawnController` detects underpopulated visible fragments, `TaleSpawnOperator` looks up existing Tier 3 `NpcSchedule` from `TaleManager` and creates an ECS entity with `TaleEntityStrategy` + visuals.
- **1 → 3 (dematerialization):** a TALE entity dies with the fragment that created it, or through the wiper; TALE NPCs are never despawned by distance. `TaleSpawnOperator.PurgeFragment` dematerialises the NPCs whose entity the purged fragment owned and records where they stood; the schedule always stays in `TaleManager` as Tier 3 (ARCHITECTURE §6.3, S0 W3). Tier 2 is unused.
- Transitions are lossless only for those kept schedules.

### Cluster Population Lifecycle

NPC populations are **per-cluster**, created on demand:

1. **Cluster activation** (`ClusterCompletedEvent` in `TaleModule`, or on demand from `TaleSpawnOperator`): `TaleManager.PopulateCluster` generates `NpcSchedule` objects deterministically from the cluster seed, skipping deviated indices, applies the baked social scenario (Phase D) and overlays the cluster's `ClusterSocialState` snapshot (Phase E).
2. **Active cluster**: All tiers running. `TaleSpawnOperator` materializes/dematerializes NPCs based on fragment visibility.
3. **Cluster deactivation** (S0 W4): once no loaded fragment has touched the cluster for 60 s real time (`TaleClusterResidency`, checked in `TaleModule`), `TaleManager.DepopulateCluster` snapshots every NPC's social state, keeps every NPC known to the player (and adds it to the skip mask), and drops the other schedules.
4. **Cluster reactivation**: the next spawn poll of a fragment touching the cluster repopulates it: regenerate from seed, **skip the kept NPCs' indices** (they are still there, unchanged), warm up without group verbs, overlay the social snapshots. The bake does not reseed groups on a return visit.

---

## Seed-Based NPC Generation

NPC populations are deterministic from the cluster seed. This enables on-demand generation and regeneration without persisting the full world state.

### Seed Hierarchy

```
World Seed: "mydear"
  → Cluster Seed: "cluster-clusters-mydear-[clusterIndex]"
    → NPC Seed: clusterSeed + "-npc-" + npcIndex
```

Each NPC's seed is computed **independently** (not sequentially from a shared RNG), so skipping one NPC does not affect any other NPC's generation. This is critical for the deviation skip mask.

### What the Seed Determines

From a single NPC seed, the following are deterministic:
- **Role** (worker, merchant, socialite, drifter, authority, nightworker, hustler, reveler — `TalePopulationGenerator.Roles`)
- **Home location** (assigned from cluster's residential locations)
- **Workplace location** (assigned from cluster's work locations)
- **Social venue preferences** (assigned from cluster's social venues)
- **Initial properties** (hunger, health, fatigue, anger, fear, trust, happiness, reputation, wealth, morality — seeded defaults with per-role variation)
- **Storylet path** — `StoryletSelector` draws with `new Random(npc.Seed + npc.ScheduleStep * 7919)`, where `Seed` is the NPC id

### NPC Count per Cluster

`TalePopulationGenerator.ComputeNpcCount`: 3 NPCs per street point, capped at 4095 (the 12-bit NPC index). Deterministic from cluster data, so NPC indices are stable across regeneration.

---

## Deviation Tracking & Persistence

### Principle

**Only save what can't be regenerated.** An NPC in primary (algorithmically generated) state can be regenerated from its seed. Only NPCs with player-caused deviations need persistence.

### Deviation States

| State | Player Impact | Persistence | Example |
|-------|--------------|-------------|---------|
| **Unobserved / never engaged** | None | Not saved; regenerated from seed | NPC the player never talked to |
| **Known to the player** | `HasPlayerDeviation` set (`Trust[-1]` or a `player_fact.*` written) | Never removed from `TaleManager`; saved; skip-masked so regeneration cannot overwrite it | Player talked to the NPC, at any time |

There is no group or "recursive" propagation: only the NPC the player talked to is marked.

### Save Format

`GameState.TaleDeviations` holds a JSON array of the deviated NPCs' schedules (cluster
index + NPC index, properties, current storylet, trust, group id, position), written in
`TaleModule` before a save. Social state (groups, trust snapshots including the player's
`Trust[-1]`) is saved separately in `GameState.TaleSocialState` (Phase E6).

### Regeneration with Deviation Skip Mask

On cluster reactivation:
1. Load deviation list for cluster: "NPC indices {7, 23, 41} are deviated" (`TaleManager.RegisterNpc` builds the skip mask)
2. Run deterministic population generator, **skip those indices**
3. The deviated schedules loaded from the save are already in `TaleManager`

The skip mask prevents duplicates without cascading seed shifts.

### HasPlayerDeviation Flag

Set only through `TaleManager.MarkPlayerContact` (which also adds the NPC to the skip mask), called from `nogameCode/nogame/modules/tale/TaleModule.cs`:
- at the end of a conversation script, by the default `chat` interaction (S1-c), and by the narration actions `tale.interact` and `tale.pay` — all through `TaleManager.ApplyPlayerInteraction` → `ApplyPlayerTrust`, the one writer of `Trust[-1]` (S1-a);
- by the narration action `tale.npc.remember`, which stores a `player_fact.<fact>` property;

and on every schedule loaded from the save (`RegisterNpc`). Any new writer of `Trust[-1]` must use `ApplyPlayerTrust`, and of `player_fact.*` must call `MarkPlayerContact`; a schedule that is `IsKnownToPlayer` without the flag is warned about and flagged.

Storylet postconditions never set it.

---

## Relationship Tiers

NPCs form relationships through repeated interaction:

| Tier | Trust Range | Behavior |
|------|-------------|----------|
| **Stranger** | 0.0–0.15 | No voluntary interaction, may interact if co-located by chance |
| **Acquaintance** | 0.15–0.4 | Greet, brief chat, aware of each other's existence |
| **Friend** | 0.4–0.7 | Ask for help, share information, seek out deliberately |
| **Ally** | 0.7–1.0 | Deep entanglement, mutual obligations, story-driving |

The ranges come from `models/nogame.relationship-tiers.json` (`/relationships/tiers`,
`RelationshipTierRegistry`). There is no rival tier; hostility shows as low trust and high
anger or fear. Group types are configured in `models/nogame.group-types.json`
(`/groups/types`, `GroupTypeRegistry`). A type's `tension` map (S4-b) says how much faster
tension grows when its members meet another type's on contested ground, e.g. criminal
`{ "patrol_unit": 2.0, "trade": 1.5 }`; a pair uses the larger entry, absent = 1. The bake does
not read this file: Chushi, TestRunner and `GroupTypeRegistryTests` mirror it in code, and a
test checks the mirrors.

---

## Key Codebase Files

| System | File |
|--------|------|
| Engine entry | `Karawan/DesktopMain.cs` |
| Headless engine | `Splash.OpenGL/Platform.cs` → `EasyCreateHeadless()` |
| MetaGen pipeline | `JoyceCode/engine/world/MetaGen.cs` |
| Fragment loader | `JoyceCode/engine/world/Loader.cs` |
| Cluster data | `JoyceCode/engine/world/ClusterDesc.cs` |
| Cluster lifecycle events | `JoyceCode/engine/world/WorldEvents.cs` (`ClusterCompletedEvent`) |
| Street generation | `JoyceCode/engine/streets/Generator.cs`, `QuarterGenerator.cs` |
| Buildings | `JoyceCode/engine/streets/Building.cs`, `ShopFront.cs` |
| Shop generation | `nogameCode/nogame/cities/GenerateShopsOperator.cs` |
| Spawn system | `JoyceCode/engine/behave/SpawnController.cs` |
| NPC spawning (legacy) | `nogameCode/nogame/characters/citizen/SpawnOperator.cs` |
| NPC spawning (TALE) | `nogameCode/nogame/characters/citizen/TaleSpawnOperator.cs` |
| TALE strategy | `nogameCode/nogame/characters/citizen/TaleEntityStrategy.cs` |
| TALE manager | `JoyceCode/engine/tale/TaleManager.cs` |
| TALE module | `nogameCode/nogame/modules/tale/TaleModule.cs` |
| NPC schedule | `JoyceCode/engine/tale/NpcSchedule.cs` |
| Storylet selector | `JoyceCode/engine/tale/StoryletSelector.cs` |
| Storylet format / library | `JoyceCode/engine/tale/StoryletDefinition.cs` |
| DES (bake, tests, Testbed) | `JoyceCode/engine/tale/DesSimulation.cs` |
| Interaction pool | `JoyceCode/engine/tale/InteractionPool.cs` |
| Population | `JoyceCode/engine/tale/TalePopulationGenerator.cs` |
| Roles | `JoyceCode/engine/tale/RoleRegistry.cs`, `models/nogame.roles.json` |
| Live social evolution | `JoyceCode/engine/tale/RuntimeSocialEvolver.cs`, `CommunityDetector.cs`, `GroupActions.cs` |
| Entity persistence | `JoyceCode/builtin/EntitySaver.cs` |
| Save hooks | `JoyceCode/engine/Saver.cs` (`OnBeforeSaveGame`, `OnAfterLoadGame`) |
| Creator registry | `JoyceCode/engine/world/CreatorRegistry.cs` |
| Day/night time | `nogameCode/nogame/modules/daynite/Controller.cs` |
| Fixed viewer | `JoyceCode/engine/world/FixedPosViewer.cs` |
| MetaGen config | `models/nogame.metaGen.json` |
| Game config | `models/nogame.json` |
| Seed RNG | `JoyceCode/builtin/tools/RandomSource.cs` |
