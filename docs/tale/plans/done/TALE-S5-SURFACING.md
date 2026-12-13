# TALE S5 — Surfacing what matters (stage plan)

> Stage S5 of [TALE-EMERGENT-STORIES.md](../proposed/TALE-EMERGENT-STORIES.md) (KAR-444). Depends on S3 (NPCs
> ask the player; done) and S4 (groups with aims; done); S4b (confrontation, the walk-up) is done
> too and is reused here. Owner, 2026-12-08: S5 before S6.
> **Status:** done 2026-12-13 (S5-a…e3: KAR-554…558, KAR-563…565; measured again at close-out, §12);
> **review GREEN** (Fable, round 3, 2026-12-08; rounds 1-2 YELLOW, all findings worked in, §10; §11
> GREEN in round 6); owner decisions D1-D4 taken 2026-12-09 (§5), D5 2026-12-12 (§11). The owner's
> in-play check (§6, last point) is still open · **Written:** 2026-12-08 · Line references are from
> `origin/master` at `dbb31054`.

TALE authors no story. S5 decides **which** of the society's situations the player gets to see,
and **how**: a marker, an NPC who walks up and asks, a line in someone else's dialogue. The
roadmap's starting target is 4-5 opportunities within 100 m of the player at any time (§8 Q4),
"checked against S0's density measurement". This plan does that check first (§2). The check
changes the stage: **the city already shows about as many offers as it has people in view, so
S5 is mostly about choosing what to show, not about making more.**

## 1. What exists (survey)

**Opportunities the player can act on today.**
- *Requests (S3).* Three types in `models/nogame.player-requests.json`: `food_delivery` and
  `lift_home` (low-stakes), `help_request` (trust-gated: the NPC's trust in the player ≥ 0.3 or
  group standing ≥ 0.15; desperate workers and drifters; a lift to the hangout or a bar).
  `PlayerRequests.FindOffer` (`JoyceCode/engine/tale/PlayerRequests.cs:91`) gives an NPC's offer,
  the first type in file order whose need holds. The only rate limit is a 120-game-minute
  cooldown per (NPC, type) after a decline (`:71`, `:107`), kept in memory; there is no cap per
  area or cluster. One request quest at a time; while it runs nobody offers (S3 D4).
- *The marker (KAR-515).* `RequestMarkerModule` (`nogameCode/nogame/modules/tale/RequestMarkerModule.cs`)
  puts a "!" over **every** materialised NPC with an offer within 40 m, refreshed once a second:
  amber low-stakes, red trust-gated.
- *The racket (S4b T4).* A gang member walks up and asks for protection money, once per gang per
  game day (`TaleModule._lookForGrudges`, `TaleModule.cs:779-850`; `RacketBook`, `Racket.cs:73-95`).
- *Being talked to.* Every conversation opens with `TaleNarrationBindings.InjectNpcProps`
  (`TaleNarrationBindings.cs:162`, offer props `:325-340`), which sets `npc.offer.*`; the scripts
  branch to `offer_help/offer_food/offer_lift` (`tale.generic.json:87-89` and the role scripts),
  guarded by `props.player.has_delivery == 'false'`.

**An NPC walking up to the player.** `WalkUpStrategyPart` with `IWalkUpPurpose { Script; OnStarted;
OnTalking; OnEnded }` (`nogameCode/nogame/characters/citizen/WalkUpStrategyPart.cs:16-22`) is
generic and says "S5 reuses the walk-up with its own purposes"; the only purpose is
`RacketOfferPurpose`. The driver `_lookForGrudges` runs once a second: player on foot, no
conversation or scene (`Narration.MayStartTalking`), no fight, no other walk-up; candidates within
`RacketRules.OfferRange` = 25 m; `ApproachChooser.Choose` (`Racket.cs:112`) ranks grudge before
racket before offer. `WalkUpBehavior`: talks at 1.5 m, gives up at 30 m or after 30 s.

**What the player's standing is.** `StandingLevel {Anonymous, Recognised, Connected, Entangled}`
with hysteresis (`PlayerStandingLevel.cs:12-50,166`), computed by `TaleManager.GetPlayerStanding`
(`TaleManager.cs:1117-1160`) and published as `player.standing` once a second. **Nothing reads
it** except the debug views: no request gate and no conversation script. The favour record has
`favour_done` and `favour_refused`; `favour_owed_player` has no writer yet (`PlayerRequests.cs:34-56`).

**Places have no names either.** `Location` has Id, Type, ShopType, QuarterIndex
(`SpatialModel.cs:10-19`); request phrases are authored per request type
(`PlayerRequestRegistry.cs:90`, "locations have no names"); only the cluster has a `Name`.

**Lines about others.** Conversation scripts are JSON (`models/tale/conversations/`), chosen by
`ConversationScriptResolver` (storylet override, `tale.{id}`, tag, role, generic). Lines about the
player from hearsay exist (`heard_*`, `tale.generic.json:168-215`), and one line about a rival
group (`at_war`, "Stay away from {props.npc.group_rival_name}"). **No line is about another
person.** **NPCs have no names**; groups do (`GroupNameGenerator`).

**Situations with several NPCs.** The escalation chain (`models/tale/escalation.json`:
`demand_protection` → `collect_protection`/`threaten_harder`, `seek_revenge`, `intimidate_together`,
…) and the group aims (`models/tale/group_aims.json`: `raid_rival`, `seek_protection`,
`offer_protection`, `contest_territory`, `make_peace`, …) run in the live game since S2b/S4. Nothing
detects them near the player and no event fires when one starts; they are visible only as NPCs
walking to or standing at a location. **Their targets are recorded nowhere**: `target_*`
postconditions are applied as property deltas on the partner when the storylet resolves
(`StoryletSelector.cs:416-420`, `TaleSocialRules.cs:367,395`); `InteractionRequest` has no target
(`InteractionRequest.cs:11-19`); `ArcStack.PendingInterrupt*` carries storylet, scope, time and
location, no NPC (`ArcStack.cs:31-44`). `raid_rival`'s target group is
`GroupAggregates.TopRivalId` (`GroupAggregates.cs:39`). Pool requests expire: `food_delivery` and
`help_request` after 60 minutes, `protection` after 360 (`InteractionPool.cs:157`, the role files'
`timeout_minutes`).

**Hooks over TALE state.** None. The pieces to build them from: `NpcSchedule.IsKnownToPlayer`
(`NpcSchedule.cs:91`), `PlayerTrust.Knows/Get`, `GetGroupStanding`, `GroupRelations`
(`TensionMax`, `TopRival`), the interaction pool's open requests, `ArcStack.PendingInterrupt*`.

**Measuring and debug views.** `NpcDensityCounter` (`SocialMetrics.cs:526-589`) counts NPCs near a
point by schedule; `TaleModule._logDensityNearPlayer` (`:637-662`) logs it hourly under
`Dc.TaleMetrics`. The ImGui TALE pane has a placeholder "Density near the player: (W9's counter,
not there yet)" (`JoyceCode/ui/Tale.cs:62`). The per-NPC overlay (`TaleOverlayModule`, 40 m) shows
role, storylet, group and trust, no offer. `PlayerOfferReachPerfTests` (S3 D7) measures how many
street points have at least one visible offer within 100 m.

## 2. Measured (2026-12-08)

The roadmap asks to check the target against the density first. Measured on the shipped city
(seed `mydear`, cluster Ufyo, 4095 NPCs, shipped storylets and requests), at 400 random street
points per game hour, 08:00-20:00. "Visible" is what the game can show: an NPC in transit or
standing on a street segment (others are indoors).

**Without a bake** (`PlayerOfferReachPerfTests`, instrumented by hand; fresh NPCs, no groups):

| hour | visible NPCs within 100 m (mean / median / p90) | visible offers within 100 m (mean / median / p90) | points with ≥ 4 offers |
|---|---|---|---|
| 10:00 | 7.1 / 6 / 15 | 1.68 / 1 / 4 | 12 % |
| 13:00 | 6.0 / 5 / 13 | 2.18 / 2 / 5 | 18 % |
| 16:00 | 5.1 / 4 / 11 | 2.77 / 2 / 7 | 26 % |
| 18:00 | 5.4 / 3 / 13 | 3.92 / 2 / 10 | 35 % |
| 20:00 | 5.9 / 4 / 14 | 5.13 / 3 / 12 | 48 % |

**With the baked medium scenario** (as the game does: scenario medium/3, freshly baked after
KAR-549; `ScenarioApplicator` on the populated city, 26 game hours of the live tick before the
samples of the second day; a scratch test, not committed, built on `GossipReachPerfTests`' setup; S5-a turns it into a Perf test):

| hour | visible NPCs within 100 m (mean / median / p90) | visible offers within 100 m (mean / median / p90) |
|---|---|---|
| 08:00 | 5.6 / 3 / 13 | 3.19 / 2 / 8 |
| 12:00 | 5.8 / 4 / 14 | 3.24 / 2 / 9 |
| 16:00 | 5.2 / 4 / 11 | 3.60 / 2 / 7 |
| 20:00 | 5.4 / 4 / 12 | 4.05 / 3 / 9 |

No trust-gated offer was visible anywhere in the city, which is right: the player is a stranger
to everyone. 182 of the 4095 NPCs are in a group.

What follows from it:
1. **About five people are in view within 100 m** (median 3-4 over the day). A target of 4-5
   *single offers* would mean nearly everyone in sight asks for something. That is the case the
   roadmap warned about ("the city would feel staged").
2. **The baked city already is that case all day**: 3.2-4.5 offers on 5-6 visible NPCs, so 60-75 %
   of the people in view would ask. Food and a lift home drive it. KAR-503 (requests against the
   size of a help) says the same from the other side. Without a bake it builds up through the day:
   about two at midday, 5.1 on 5.9 at 20:00.
3. So the target is reached in numbers already. What is missing is **choosing**: which two or
   three of the many needs the player sees, and a mix that changes with standing. More offers are
   not needed; different ones are.

### 2.1 Situations, measured

The same baked run counted the NPCs whose current storylet is one of the escalation chain, the
group aims or the authority's investigations. This counts **NPCs, not situations**: some of these
storylets involve one NPC only (`investigate_complaint`, `form_gang`, `leave_gang`), so the figures
are upper bounds. In the whole city, at any sampled hour:
- **the authority's** `investigate_complaint` (90-215 NPCs) and `prepare_arrest` (7-34) make up
  almost all of it;
- **group aims**: `answer_protection` 5-15, `seek_protection` 1-5, `make_peace` 1-3;
- **the crime chain**: `demand_protection`, `collect_protection`, `threaten_harder`,
  `intimidate_together`, `seek_revenge` each run for **0-3 NPCs in a city of 4095**.

Near the player it is rarer still: 0.02-0.07 situation NPCs within 100 m of a street point, and
only 2-7 % of street points have one at all (most of them an authority NPC investigating).
**The player practically never walks past a conflict.** It matches the owner's impression
(KAR-503, 2026-12-08: "only little incidents"). Without a bake there were none at all.

## 3. Approach

### 3.1 One definition of an opportunity, one scan

An **opportunity** is something the player can act on now, with a consequence in TALE, traceable
to TALE state. S5 knows four kinds:

| kind | what | source (the trace) |
|---|---|---|
| `request` | an NPC would ask the player (S3) | NPC id, request type, `FindPlayerOffer` |
| `approach` | an NPC would walk up: the racket offer today, a request in S5 | NPC id, purpose |
| `situation` | an NPC pressing another NPC or group, the player could step in | a `PressureBook` record (below) |
| `hook` | trouble of someone the player knows (§3.4) | hook id, subject NPC or group |

A pure `OpportunityScan` in `JoyceCode/engine/tale/` takes the cluster's NPCs, the player's
position and the game time, and returns the opportunities within a radius, each with its source.
The game calls it once a second around the player, over materialised and visible-by-schedule NPCs.
The Perf test calls it on the baked city. The debug pane and the marker read the same result.
So "each opportunity can be traced to TALE state" is true by construction: no opportunity exists
without its source.

**The `PressureBook`.** TALE does not record whom an escalation is against (§1), so neither
`situation` nor hook H2 could be derived. S5-a adds a small in-memory book, modelled on
`RacketBook`: (target NPC or group, aggressor NPC and group, storylet, at), dropped after a game
day. It is stamped in `TaleSocialRules.ApplyEncounterConditionals` (`TaleSocialRules.cs:369,397`)
from the branches it already returns, when a `then` key starts with `target_` and the storylet is
in the set. The book is an optional sink on `TaleSocialRules` (default none), set only on the live
rules (`TaleManager.cs:447`, used by `TaleManager.TickLiveSocial`, `:1757-1774`). The DES
(`DesSimulation.cs:106,524`), the orphan rules (`TaleManager.cs:1623`) and so Chushi's bake and the
Testbed have no book and stamp nothing. The pure, static
`StoryletSelector.ApplyConditionalPostconditions` stays untouched. The book belongs to the
`TaleManager` and is written under `_loSocial`, as the call is.

The set is what the content gives a target: `demand_protection` (`target_fear`), `raid_rival`,
`contest_territory` (`target_group`: the target group is the encounter partner's `GroupId`), and
`answer_protection`/`offer_protection` as the counter-side. **The later chain steps
(`collect_protection`, `threaten_harder`, `intimidate_together`, `seek_revenge`) have no target in
TALE today**: they carry only a location. So H2 sees the first demand, not what follows it.
Giving them a target is content work for KAR-553 (§3.7), not S5's. It is not persisted: after a load the
book is empty and fills again as the society acts. Pressure from before the save is forgotten,
which costs a rumour, not a quest.

### 3.2 The budget: choose, don't add

Within 100 m of the player at most **N surfaced opportunities** (start: N = 3, owner D1). The rest
stay **latent**. A latent NPC still has its need, and still asks if the player talks to it (owner
D2), but it gets no marker and does not walk up. That keeps the city from looking staged without
making it poorer for a player who talks to people.

Choosing which to surface, in order:
1. **People the player knows first**: an NPC with `Trust[-1]`, a favour, or a group the player
   has standing with. Their needs are the ones with a story attached.
2. **The mix for the standing level** (§3.3).
3. **Variety**: no two of the same request type while another type waits.
4. **Nearest** last.

**Stable, not flickering**: a surfaced opportunity stays surfaced until it ends, is accepted or
declined, or the player is 120 m away. It is not replaced because a better one appears a second
later. **Nothing new is surfaced while N or more are surfaced within 100 m.** Walking can briefly
carry more than N (surfaced ones still within 120 m), never through new surfacing.

**Nothing is surfaced while a request quest runs** (S3 D4 stays): the marker already hides then,
and the scan returns no `request` or `approach` while `TaleNarrationBindings.PlayerHasRequestQuest()`
holds, so no NPC walks up to a player who could not accept.

**Radii.** The budget counts within 100 m (the roadmap's measure). Markers are drawn within 40 m
as today, for the surfaced set only. Walk-ups start within 25 m (`RacketRules.OfferRange`).

The surfaced set lives in memory. After a load it is chosen again, so a marker may move.

**Refilling.** When slots free up together (a request quest ends, so up to N slots are free at
once), the budget fills one slot per scan (a second apart). Markers then appear one after another,
not all at once.

### 3.3 The mix follows the standing level

Roadmap §9.3 gives each level what becomes possible. S5 makes that real in **what is surfaced**:
markers and walk-ups. Who may ask at all is not changed. S3's gate (`PassesGate`,
`PlayerRequests.cs:96`: the NPC's trust ≥ 0.3 or group standing ≥ 0.15) stays as decided, so an
NPC who passes it asks when the player talks to it, even below Connected (D2).

| level | surfaced |
|---|---|
| Anonymous | low-stakes requests only; no unsolicited approach except the racket (S4b) |
| Recognised | + an NPC who knows the player may walk up with a low-stakes request; rumour lines (§3.5) |
| Connected | + trust-gated requests surfaced and walked up with; hooks about the player's group |
| Entangled | + hooks about rival groups both asking (dilemmas; see D5) |

The density (N) stays the same at every level; its texture changes. This is the first reader of
`player.standing` outside the debug views.

**When this starts, in play.** First contact sets an NPC's trust in the player to 0.15
(`PlayerStanding.cs:17`). A conversation adds 0.02, a fulfilled request 0.4. So "knows the player"
(≥ 0.30) in practice means *was helped by the player*, and Recognised needs three such NPCs (or
hearsay). Request walk-ups therefore begin after about three fulfilled requests. Before that the
player meets markers and the racket only.

### 3.4 Hooks: trouble of people the player knows

A hook is a small detector over TALE state about someone the player **knows** (`Trust[-1]` at or
above the recognised threshold, or a favour either way, or the player's own group standing ≥ the
connected threshold). Three to start, each a pure function with a test:

- **H1 unclaimed ask.** A known NPC has an open pool request nobody has claimed for at least half
  its lifetime (`EmittedAt`, `Timeout`). Types with a `PlayerRequestRegistry` definition (food,
  help) are excluded: they reach the player as S3 offers. With today's content H1 fires for
  `protection` (360 min), `trade_service` (120), `restock_supply` (90) and `crime_report`.
- **H2 under pressure.** A known NPC, or a group the player has standing with, is the target of a
  `PressureBook` record.
- **H3 at war.** A group the player has standing with has a rival above `RivalTension`.

A hook becomes an opportunity when its subject is within reach. Otherwise it becomes material for
a rumour line (§3.5), which tells the player where to go. Nothing new is persisted: hooks
read what TALE saves anyway, plus the in-memory `PressureBook`.

### 3.5 Delivery

**a) Markers: only what is surfaced.** `RequestMarkerModule` reads the scan's surfaced set instead
of every offer. Colours stay.

**b) An NPC walks up with a request.** A second `IWalkUpPurpose`, `RequestOfferPurpose`, whose
script is the NPC's own (resolved as for "E to talk"), so the offer branch of its script opens.
The approach driver (today inside `_lookForGrudges`) becomes one driver with one more candidate
code, `Ask`. `ApproachChooser` ranks it after grudge, racket and the racket's offer. Gates:
- the NPC's offer is surfaced, and the level allows an approach (§3.3);
- the NPC knows the player (`Trust[-1]` at or above the recognised threshold), or the request is
  trust-gated;
- at most **one unsolicited approach per 2 game hours** (2.5 real minutes; owner D3), and the same
  NPC at most once per game day;
- the existing gates: player on foot, no conversation, scene, fight or other walk-up; no request
  quest running (§3.2).

`RequestOfferPurpose.OnStarted` stamps the rate book (as `RacketOfferPurpose` stamps the racket's),
so a walk-up that breaks off is not repeated a second later. The book is in memory like
`RacketBook`: a reload resets it. `ApproachChooser` gets an `Ask` branch within `OfferRange`; the
racket offer's "nearest fighting role first" does not apply to it.

Declining a walk-up counts as declining the request (the existing cooldown and, for trust-gated
requests, `favour_refused`).

**c) Rumour lines.** When a conversation opens, the speaker may carry one hook it would know about:
its subject is in the speaker's group, or the speaker trusts the subject ≥ 0.5. New props
`npc.rumour.kind / subject / place / group`, and new nodes in `tale.generic.json` (and the role
scripts that override `entry`): "rumour_unclaimed", "rumour_pressure", "rumour_war". A rumour
names its subject by **name** (owner D4, §3.5d) and a place. Places have no names (§1), so the
place is a new `PlacePhrase(location, speakerPosition)` built from the location's Type/ShopType, a
compass direction and a coarse distance: "Mara Okafor, down at the bar a few streets north". The
phrase table (shop types to words, distance bands) is S5-d content. It ranks after an offer of the
speaker's own, and before hearsay about the player.

**d) NPC names (owner D4, 2026-12-09).** TALE NPCs get generated names:
- **Derived, never saved.** The name comes from the NPC's seed like its model does
  (`TaleSpawnOperator.ModelFor`, `RandomSource.Mixed(cluster key + "-npc-" + NpcIndex + "-model")`),
  with its own stream (`… + "-name"`). It is the same in every session and needs no save field.
- **It fits the model.** The first-name list follows the model file's `man_`/`woman_` prefix (all
  pooled models carry one: the default pool in `CharacterModelDescriptionFactory.cs:14-27`, every
  `models` list in `nogame.roles.json`), so a woman's model never gets a man's name.
- **One pick of the model.** The model pick (`rnd.GetFloat() * pool.Count`,
  `CharacterModelDescriptionFactory.cs:33-37`) moves into a JoyceCode helper (`NpcLooks.ModelFile(seed
  stream, pool)`), and `CreateCitizen` calls it. The name generator (`NpcNames`, JoyceCode) takes the
  same model file and its own `-name` stream. So the ImGui pane (JoyceCode, which cannot see
  `nogame`) and the game reach the same model and name, and the look-alike guarantee of the lift
  passenger (KAR-526) still rests on one pick. The lift passenger's stand-in
  (`LiftPassenger.ModelOf`) uses the same name, and in its fallback (no cluster or unknown role) the
  name comes from the same fallback stream.
- **Content in code, as for groups** (`GroupNameGenerator`): first-name lists per gender and a
  surname list. No new include under `models/nogame.json` (Chushi's scenario check reads those
  timestamps, rule 7af358ca).
- **Where it shows.** A prop `npc.name` at conversation open. On first contact the NPC introduces
  itself ("I'm Mara."). `met_player` is still false throughout the first conversation, because the
  chat's trust is applied when it ends (`PlayerConversation.cs:49-56`), so no new prop is needed.
  The introduction is a line spoken **before** the `entry` chain, not a new `goto` target, so it
  does not displace offers or hearsay. It goes into `tale.generic.json` and the role scripts that
  define their own `entry`. The racket's walk-up (`tale.racket`) does not introduce itself. The
  player learns the names of people they meet. Rumour lines use it, and so do the overlay and the debug pane (both dev only). There
  is no name tag over NPCs in play.
- **Rumours name only people the player knows**, since hooks are about known people (§3.4), so
  the player has met everyone a rumour names.

### 3.6 Debug views and test verbs

- ImGui TALE pane: the placeholder line becomes "Opportunities within 100 m: surfaced n / latent m
  (request a, approach b, situation c, hook d)". A tree node lists each with its source.
- Overlay: an NPC with an opportunity shows `S:` (surfaced) or `L:` (latent) and its kind.
- Test verbs, so game scripts declare their state instead of depending on what a run produces
  (rule c024cefd):
  - `test.tale.opportunities` reports the scan around the player as an event;
  - `test.tale.know <selector> <trust>` makes an NPC know the player at that trust, through
    `TaleManager.ApplyPlayerTrust` (rule 6da1a279) with the delta from the current value, taken
    as `PlayerTrust.FirstContact` (0.15) for an NPC who does not know the player yet;
  - `test.player.standing <level>` sets `TaleManager.StandingOverride`, read by both the standing
    publisher's caller and the scan, cleared on game load (a test override, never saved);
  - `test.tale.pressure <subject> [by <aggressor>] [tell <speaker>]` writes a `PressureBook`
    record and, with `tell`, sets the speaker's trust in the subject to 0.5, so the speaker knows
    of it without sharing a group (group membership is decided at runtime, rule c024cefd);
  - H3's rivalry is tested in xUnit only (no verb can declare a group in the game).

### 3.7 Situations

§2.1 shows that conflicts are rare in the whole city (a handful of NPCs at a time), not just
hidden indoors. Two consequences:
- S5 counts them (`situation`) and leads the player to the few there are. Hooks H2/H3 and rumour
  lines point at them, so a conflict involving someone the player knows is not missed only
  because it happens three streets away.
- **How often conflicts arise is not S5's to tune.** It depends on the escalation and group-aim
  content, the group share (182 of 4095) and the needs. It gets its own ticket next to KAR-503
  (KAR-553), measured with S5-a's Perf test. S5 surfaces what the society does; it
  does not make the society do more.

## 4. Work packages

| WP | content | done when |
|---|---|---|
| **S5-a** measure (KAR-554) | `OpportunityScan` (request, approach, situation; hook as a stub), the `PressureBook` and its stamps, the debug-pane line and node, overlay tag, `test.tale.opportunities`, `OpportunityDensityPerfTests` on every baked medium scenario, ticking a game day before sampling as §2 did (the book starts empty) | the Perf test prints, per hour, offers, situations and the pressure records near street points; the pane shows the same in game; xUnit for the book's stamps |
| **S5-b** budget (KAR-555) | the budget and choice (§3.2), the standing mix (§3.3), markers on the surfaced set only, `test.player.standing` | xUnit: never a new surfacing while ≥ N; the choice order; a player standing still sees no surfacing change for at least 10 game minutes unless an opportunity ends. Perf: ≥ 1 surfaced within 100 m at ≥ 75 % of street points 10-20 h (S3 D7's gate kept) and the latent share printed |
| **S5-c** walk-up (KAR-556) | `RequestOfferPurpose`, the `Ask` candidate and chooser branch, the rate book, `test.tale.know`; a game script: `test.player.standing recognised`, then `test.tale.know` and `test.tale.need` on one NPC, the player arrives on foot (KAR-538), the NPC walks up with its request, the player accepts | game script green in CI |
| **S5-d** hooks and rumours (KAR-557) | `NpcNames` and `npc.name` with the introduction line (§3.5d), H1-H3, `PlacePhrase` and its table, rumour props and lines, the `hook` kind in the scan, `test.tale.pressure` | xUnit: names deterministic per seed and fitting the model's prefix, per hook (H3 with declared groups), `PlacePhrase`; a game script: `test.tale.know` on a subject, `test.tale.pressure <subject> tell <speaker>`, `test.tale.talkTo npc:<speaker>`, the rumour line is heard |
| **S5-e** (D5, KAR-558) | taking sides (§11): e1a the ask and pay, e1b the secret, e2 drive and inform, e3 fight | §11.8 |

S5-a first. Its numbers on the baked city may move N (D1) before S5-b starts.

## 5. Decisions (owner)

Taken on 2026-12-09:
- **D1 target: at most 3** surfaced within 100 m at once, at least 1 where anyone offers. That
  is 2-3 markers in a busy street and 1-2 in a quiet one.
- **D2 latent offers: still ask.** An NPC that is not surfaced still asks when the player talks to
  it, under S3's unchanged gate.
- **D3 walk-up rate:** one unsolicited approach per 2 game hours (2.5 real minutes), the same NPC
  once a game day, only from NPCs who know the player.
- **D4 naming: TALE NPCs get generated names**, not the recommended role/place/group description.
  See §3.5d. The place phrase is still needed.

Taken on 2026-12-12:
- **D5 taking sides: now, as S5-e** (§11). Asks of all four kinds: deliver or drive, fight a
  named member of the rival, tell where the rival's people are, pay. Only an Entangled player is
  asked. The cost with the other group comes **only if it finds out**. Helping one side **tips
  the war**: it weakens the other group, not just moves the player's standing.

## 6. Verification

- xUnit: the scan's sources, the budget's choice and stability, the level mix, each hook, the
  rumour selection; no wall-clock asserts.
- Perf (by hand): `OpportunityDensityPerfTests` on the baked medium scenario, numbers into the
  status fragment.
- Game scripts in CI: S5-c's walk-up with a request, S5-d's rumour.
- In play: the owner sees a street with two or three markers, not seven; a known NPC walks up now
  and then; the debug pane's line matches.

## 7. Risks

- **One scenario, one city.** §2 used scenario medium/3 in Ufyo. S5-a's Perf test runs over all
  baked medium scenarios before the budget is fixed.
- **The visible-by-schedule count is not the materialised count.** Materialised NPCs are those in
  loaded fragments. S5-a logs both in game, as `_logDensityNearPlayer` does today.
- **The `PressureBook` is a new record of what the society does** and the only new state. If it
  missed a storylet that targets someone, hooks would stay silent about it. The stamp sits in one
  place (where `target_*` postconditions apply), with a test per named storylet.
- **Approaches can annoy.** The rate (D3) is a first guess, to be tuned in play like the racket's.
- **KAR-503 overlaps**: it balances how often requests are offered against the help's size. S5
  changes how many are *shown*, not how many NPCs *need*. KAR-503 remains open for the latter.

## 8. Not in S5

- No new request types except S5-e (D5).
- No player-facing standing display (roadmap §7).
- No change to how needs arise (hunger, fatigue rates); that is KAR-503.

## 9. Docs to update along the way

`docs/tale/docs/ARCHITECTURE.md` (the scan, the budget, the walk-up driver), the roadmap's S5
section (pointing here), `docs/tale/docs/concepts/NARRATION.md` (rumour props), status fragments
per WP.

## 10. Review record

- **Round 1 (Fable, 2026-12-08): YELLOW.** Survey verified (three line slips, fixed). Worked in:
  escalation targets are recorded nowhere, so `situation` and H2 now rest on a new in-memory
  `PressureBook` (§3.1, in S5-a); H1 could not fire for food/help (60-minute timeouts), so it is now
  "half its lifetime" with the types listed (§3.4); §3.3 contradicted D2, so the level now changes
  only what is surfaced and S3's gate stays (§3.3); no surfacing and no walk-up while a request
  quest runs (§3.2, §3.5b); test verbs for pressure, rivals, knowing and standing so S5-c/d's game
  scripts declare their state (§3.6, §4); places have no names, so there is `PlacePhrase` (§3.5c);
  the cap is now hard for new surfacing, and the S5-b criterion tests stability rather than the cap
  itself (§3.2, §4); rate stamps in memory, stamped on start, `Ask` chooser branch (§3.5b); §2.1
  counts NPCs, not situations (§2.1); when walk-ups start in play (§3.3).
- **Round 2 (Fable, 2026-12-08): YELLOW.** Ten of eleven fixes verified, including the live stamp
  site. Worked in: the `PressureBook` set is now what the content gives a target, and the later
  chain steps are named as having none (§3.1); the stamp sits in
  `TaleSocialRules.ApplyEncounterConditionals`, so the bake stamps nothing (§3.1); the rumour game
  script uses `pressure … tell <speaker>` instead of group membership, and H3 is xUnit-only (§3.6,
  §4); H1 excludes S3 request types by rule (§3.4); `test.tale.know` sets a value, and
  `test.player.standing` is one override read by publisher and scan (§3.6); S5-c's script setup
  (§4); the Perf test ticks a day first (§4); refilling one slot per scan (§3.2).
- **Owner decisions (2026-12-09):** D1-D3 as recommended; D4 the alternative, generated names
  (§3.5d added, in S5-d). D5 open; S5-e stays in triage.
- **Round 4 (Fable, 2026-12-09, §3.5d only): GREEN.** Seed path, prefixes and `met_player`
  verified. Worked in: one model pick in a JoyceCode helper, so the pane and the game agree
  (§3.5d); the introduction is a line before `entry`, not a branch, and the racket skips it.
- **Round 3 (Fable, 2026-12-08): GREEN.** All round-2 fixes verified. Two notes worked in: the book
  is an optional sink set only on the live rules, since the DES and the orphan rules call the same
  method (§3.1); `test.tale.know` counts from first contact for a stranger (§3.6).

- **Round 5 (Fable, 2026-12-12, §11 only): YELLOW.** Worked in: the fear exit is
  `leave_group_at_war`, and `make_peace` is a second exit (§11.4); a trust drop alone makes no
  grudge (`HoldsGrudge` needs a hit), so that consequence is an open point (§11.9); the fight
  marker reads the entity, not `GetWorldPosition` (the door) (§11.6); `side_pay` is a quest-less
  branch with its own event, and `fund_war` joins `PaymentInteractions` (§11.2); `take_sides`
  counts as gated everywhere `IsTrustGated` is read, and only Entangled surfaces it (§11.1); the
  raid interrupt goes through a new `TaleManager.InterruptNpc`, set before the release, and "may"
  play out (§11.4); the leak check sits in `TickLiveSocial`'s loop, which has the groups (§11.5);
  the quest saves B's id (§11.3); a fight is seen by B's members present, as any punch is
  (§11.5); the fight's target prefers someone the player knows (§11.2); S5-e1 split in two, the
  Perf leak test stamps its own secret (§11.8).
- **Round 6 (Fable, 2026-12-12, §11 only): GREEN.** All thirteen fixes verified. Four corrections
  worked in: the socialite and authority scripts get the offer nodes too (§11.2); `takes_sides`
  goes into `HeardFacts` as well (§11.5); a *lapsed* ending for a fight whose target is gone
  (§11.6); `HasRivalGroup` beside the id (§11.3). The drop-off witness is a full finding out, and
  `tale.side.paid` reads the current offer (§11.2, §11.5).

## 11. S5-e: taking sides (KAR-558)

> Owner D5, 2026-12-12 (§5). Line references are from `origin/master` at `415541c1`.

Two groups at war, and the player stands well with both. A member of one asks the player to act
against the other. The player can say no, do it openly, or do it and hope the other side never
hears. Nothing here is a storyline: the ask, its cost and its effect on the war are all read from
and written into TALE state that exists already (groups, relations, trust, facts, gossip).

### 11.1 Who asks, and when

An NPC asks the player to take sides when all of these hold:
- **The player is Entangled** in the cluster (`player.standing`, or `StandingOverride`). Owner D5:
  only then. Entangled needs favours in two directions and two rival groups to enter, one of each
  to stay (`PlayerStandingLevel.cs:171-173`); the gates below are checked on their own, not
  inferred from the level.
- **Its group A has a rival B** (`GroupRelations` tension ≥ 0.5, the S4 definition of "at war").
  If A has several, B is `TopRival` (`GroupRelations.cs:87`).
- **The player has something to lose with B:** B's standing is at least
  `ConnectedStayStanding` (0.10) and **positive** (`Measure` counts |standing|, so a feared player
  can be Entangled too; a dilemma needs B to like the player).
- **The asker passes S3's trust gate** (trust ≥ 0.3, or A's standing ≥ 0.15; `PassesGate`,
  `PlayerRequests.cs:193`).
- **A has not asked today:** once the player accepts or declines one take-sides ask from A, no
  other member of A asks until the next game day. Kept in memory (`SideBook`, like `RacketBook`);
  a reload resets it. B's members may still ask the opposite: that is the dilemma.

Both directions are symmetric: a member of B can ask the player to act against A under the same
rules.

**The kind is gated everywhere.** `PlayerRequestDefinition.IsTrustGated` reads only
`trust_gated` (`PlayerRequestRegistry.cs:49`), and it decides the surfacing budget's
`Allowed`/`MixRank` (`SurfacingBudget.cs:97-115`), `TaleManager.TraitsOf` (`:1423`),
`WalkUpAsk.MayAsk` (`:84`), the marker colour (`RequestMarkerModule.cs:46`) and the decline's
`favour_refused` (`PlayerRequests.cs:330-335`). It becomes `IsGated`, true for `trust_gated` and
`take_sides`, at every one of those readers; `SurfacingBudget.Allowed` adds "Entangled or above"
for `take_sides`. So a take-sides ask is surfaced and walked up with only at Entangled (§3.3), is
red, and its decline is a refused favour.

**`FindOffer` and `Accept`.** The rules above cannot be said in `HasNeed`, and `FindOffer` takes
the first type that fits. A take-sides branch runs **before** the loop, in both `FindOffer` and
`Accept` (which re-checks the offer, `PlayerRequests.cs:271`): it checks §11.1, picks the ask
(§11.2) and builds the offer; failing that, the loop runs as today. The four types are skipped
inside the loop.

### 11.2 The four asks

Four new request types in `models/nogame.player-requests.json`, `"kind": "take_sides"`. Each
reuses what exists where it can.

| type | the NPC says | how it is done | done when |
|---|---|---|---|
| `side_drive` | "Get me to the Syndicate's bar." | the **lift** quest (S3), to B's hangout (`deliver_to: "rival_hangout"`, ≥ 150 m) | the passenger is dropped there |
| `side_inform` | "Have a look at their place and tell me who's there." | the **delivery** quest (S3): pickup is B's hangout ("their place"), delivery is A's hangout | the player reaches A's hangout after B's |
| `side_fight` | "Teach Mara Okafor a lesson. She's at the bar a few streets north." | a new quest phase that follows one NPC (§11.6) | the player hits that NPC (`assault`) or beats it (`lost_to_player`) |
| `side_pay` | "We need 60 for this. You in?" | in the conversation, no quest | the player pays |

- **Who asks what.** `side_drive` only from a role that raids (`raid_rival`'s roles: drifter),
  because the passenger raids on arrival (§11.4). `side_inform` and `side_drive` need B to have a
  hangout. `side_fight` needs a B member with a schedule in the cluster that is not held. Among
  the asks the NPC can make, one is chosen per (NPC, game day) by a stable hash, so it does not
  change between two conversations on the same day and varies across days.
- **Order among offers.** The take-sides branch runs first: an NPC who could ask either a
  take-sides favour or a food delivery asks the former.
- **`side_pay` has no quest.** Its offer has no pickup and no destination. Accepting it is not
  `tale.request.accept` (that always starts a request quest, `TaleModule.cs:444-466`) but one new
  event, `tale.side.pay`: its handler takes the cash through `PlayerConversation.Pay` with
  `fund_war`, and only if that succeeded applies §11.3's success and §11.4's effects
  (`PlayerRequests.CompleteTakeSides`) and, from S5-e1b, stamps the secret. One event, so the
  effects never follow a payment that did not happen. It credits the asker and B from
  `TaleNarrationBindings.CurrentOffer`, not from the session alone, and reports `tale.side.paid`.
  *(As built, S5-e1a: the review's two events became one.)* `fund_war` joins
  `PlayerConversation.PaymentInteractions` (`PlayerConversation.cs:43`). The paying choice is
  shown only when `player.cash` ≥ the amount; otherwise the player can only say "I don't have
  it", which is not a decline (no cooldown, no penalty).
- **The fight's target** is a member of B the player knows (`IsKnownToPlayer`), the one the asker
  trusts least (ties: lower id). If the player knows none, the asker names the least trusted by
  role and place ("their bouncer, at the bar a few streets north"), so a name is only ever one
  the player has met (§3.5d). The place comes from `PlacePhrase`.
- **Pool requests.** `Accept` emits a pool request claimed by the player when the NPC has none
  (`PlayerRequests.cs:276-280`). For the quest asks that stays: no role can fulfil a `side_*`
  request (`_capableRoles`, `TaleManager.cs:2135-2145`), so it resolves nothing abstractly.

New props for the dialogue: `npc.offer.rival_name`, `npc.offer.target_name`,
`npc.offer.target_place`, `npc.offer.amount`. Offer nodes `offer_side_drive/inform/fight/pay` in
`tale.generic.json`, `tale.tag.routine.json` and the five role scripts with their own `entry`
(drifter, merchant, worker, socialite, authority; the last two have no offer nodes yet, as S5-d
put `rumour_war` into all of them), beside the existing offer nodes.

### 11.3 What it brings, and refusing

Helping is a favour to the asker, as S3's trust-gated help is:
- **Success:** `help` on the asker (+0.4, the S3 value), `favour_done`, and A's standing moves
  with it (S1-e). `side_pay` applies `fund_war` instead (+0.2 trust, `wealthPerCash` like `pay`),
  since money is not playing time (rule fd7d32f8). `fund_war` is not a bribe and not in
  `PlayerGossip._factMap`: it is not retold.
- **Failure** (deadline, given up): `let_down`, as S3.
- **Declining:** `refused_me` and `favour_refused`, as S3's trust-gated decline. B never learns of
  a refusal.
- **B is fixed at the ask.** `PlayerRequest` and `RequestQuestData` gain `RivalGroupId`
  (additive in the saved JSON, as `HasPoolRequest`/`PoolRequestId` are, `RequestQuestData.cs:18-19`:
`HasRivalGroup` plus the id, so a missing value is never read as group 0; an older save has none
and applies no war effects). At success the
  war effects (§11.4) apply only if that group still exists. If it dissolved or made peace
  meanwhile, the asker still gets its favour; B gets nothing.

### 11.4 It tips the war

On success, before any finding out. All property writes go through one helper
(`TaleManager.ApplyGroupProperties`, under `_loSocial`, clamped); none writes trust.
- **B is weakened.** Every member of B gets `fear` +0.1 (`side_fight`: +0.05 for the group; the
  target gets the punch's own +0.25). Group fear opens two exits from a war:
  `leave_group_at_war` (`group_aims.json`: in a group, `group.fear_mean` ≥ 0.2,
  `group.tension_max` ≥ 0.5; the member leaves), and `make_peace` (`fear_mean` ≥ 0.15 with
  `anger_mean` ≤ 0.45). A group that loses members can drop below what detection keeps, and its
  war ends with it; or the two make peace. Either way the player's help moves the war toward an
  end, by S4's own rules.
- **A is emboldened.** Every member of A gets `fear` −0.05.
- **The war goes on:** A–B tension +0.1 (`GroupRelations.Grow`).
- **`side_drive`: the raid.** A new `TaleManager.InterruptNpc(npcId, storylet, at, locationId)`
  sets the interrupt and raises `OnInterruptSet` (a bare `ArcStack.SetInterrupt` raises nothing,
  `TaleManager.cs:449`). It is called **before** `PassengerHandover` releases the NPC
  (`PassengerHandover.cs:60-62`; the release sets `CurrentEnd = now`, `TaleManager.cs:636-637`),
  so the next storylet is `raid_rival` at B's hangout. Its `postconditions_if`
  (`target_group: rival`) fire only on a live encounter with a member of B during the 40-minute
  raid (`TaleSocialRules.cs:373-396`), so the raid **may** play out on B; the fear above does not
  depend on it.
- **`side_inform`: A raids next.** The asker gets `raid_rival` the same way, if its role has it.
- *As built, S5-e2:* `InterruptNpc` runs in the quest's completion (`PlayerRequests.Complete`), which
  `RequestQuestStrategy._end` calls right after it starts the handover - the release comes frames
  later, so the interrupt is in place first. A storylet the asker's role may not run is skipped.

These values live with each type in the JSON (`on_success.rival_properties`,
`own_properties`, `tension`, `asker_interrupt`), not in code.

### 11.5 Finding out (owner: the cost only if B finds out)

**The secret.** A successful ask stamps `player_fact.sided_day` (the game day, as `targetDayFact`
does, `PlayerInteractions.cs:83`) on the asker. That is saved with its properties, like every
player fact, so a secret survives a reload.

**How B finds out:**
1. **Gossip.** When **any member of A** meets a member of a group at war with A (tension ≥ 0.5)
   in a live encounter, within `LeakDays` (7) of the deed, the deed leaks with `LeakChance` (0.5).
   The check sits in `TickLiveSocial`'s encounter loop beside the `_gossip` call, which holds
   `live.Lock` and `_loSocial` and has the groups and relations. It draws from its own seeded
   source, only when such a meeting finds a secret in the group, so `Exchange`'s draws do not move.
   *(As built, S5-e1b: the group holds the secret, as §11.9 foresaw. Measured live in Ufyo,
   `SideLeakPerfTests`, 8 wars of the baked medium scenario: a single asker met a rival member
   within 7 days in 13 % of cases; with the group holding it, 62 % of deeds leak at chance 1, 50 %
   at 0.5, 12 % at 0.3. And all 8 wars fell below 0.5 tension within the 7 days - a finding for
   KAR-553.)* The DES and the bake have no player facts and
   draw nothing. Closest-ties telling (KAR-499) does not leak: ties across a war are what it would
   need, and they are rare.
2. **Seen at it.** `side_drive` only: at drop-off, a member of B within 25 m with line of sight
   (`WitnessSelector`) sees who brought the raider. That is B finding out: the full cost below.

**A fight is seen, as any punch is.** `assault` has its witness block (25 m, `saw_assault`), and
`hit_me`/`saw_assault` travel as `hurt_someone` (`PlayerGossip.cs:22-31`). So a fight at B's bar
costs the player with the victim and with B's members who watch, at once, as any assault does.
What they do not learn is **who sent the player**: the group-wide `sided_against_us` comes only
through the leak. A fight is therefore never free with B; drive, inform and pay can be.

**What it costs.** Once B finds out, every member of B who knows the player gets a new
interaction `sided_against_us` (trust −0.25, `anger` +0.1, fact `sided_against_us`; cooldown a
game day, so two leaks on one day cost once), through `ApplyPlayerInteraction` (rule 6da1a279).
The secret is cleared on the asker: one deed is found out once. The trust loss usually costs the
player B's standing, and with it Entangled. **And B's fighters come after the traitor** (owner,
2026-12-12): `sided_against_us` counts in `ConfrontationRules.HoldsGrudge`
(`Confrontation.cs:110-114`) beside `hit_me` and `ran_me_over`: a member of B whose role fights
back and who is not too afraid confronts the player (S4b T2) while its trust in the player is
below 0.30 (`SideRules.BetrayalGrudgeTrust`). *(As built: not the hit's 0.05 - the −0.25 takes a
0.35 friend to 0.10, which would never reach it. Helping the NPC back above 0.30 ends the hunt.)*
That is the dilemma's price.

**What the rest hear.** `player_fact.sided_against_us` travels as heard fact `takes_sides`
(`PlayerGossip._factMap`, and `HeardFacts`, `PlayerGossip.cs:36-37`, so narration publishes
`heard_takes_sides`). A new line on B's side: `npc.player_fact.sided_against_us` > 0 routes
the entry to `sided_against` ("You ran for the Rusted Syndicate. We know."), after `hostile`,
before any offer.

### 11.6 The fight quest

`RequestQuestStrategy` knows "to the pickup, then to the delivery point". `side_fight` adds a
third shape: **follow one NPC**. The goal marker sits on the target, read once a second: the
entity's position when materialised (as `RequestQuestStrategy._entityPositionOf`, `:104-110`),
else the schedule's (`GetWorldPosition`, which is a location's door). The quest listens for a new
`TaleManager.PlayerInteracted(npcId, interactionId)` event, raised by `PlayerInteractions.Apply`
on the logical thread (`PlayerActionReporter.Report` reaches it there,
`PlayerActionReporter.cs:28-36`). `assault` or `lost_to_player` on the target completes it. Being
knocked out does not end it; the deadline (180 game minutes) does. The quest data saves the
target's id. A target whose schedule is gone ends the quest without the player's fault: no
`let_down`. Today every failed ending applies `on_fail` (`RequestQuestStrategy.cs:194-204`,
`PlayerRequests.cs:362-368`), so S5-e3 adds a third ending, *lapsed*, that applies nothing.
*As built, S5-e3:* the leg is `FollowNpcStrategy` (the marker moves after the target once it is 8 m
off); the asker names the target `npc.offer.target_name` (its name if the player knows it, else
"their <role>") and `npc.offer.target_place` (`PlacePhrase` from the asker). The fight's war effect on
B is fear +0.05 for the group; the punch brings its own.

### 11.7 Debug views and test verbs

- ImGui TALE pane: a "Secrets" node lists each asker with a secret, its group, the deed's day and
  the days left; the overlay shows `secret` on such an NPC.
- `test.tale.war <selectorA> <selectorB>` declares a war: each selected NPC and its nearest other
  NPC become an authored group (`RuntimeGroup.Authored`, as `GroupActions` forms them), the two
  groups get tension 1.0, and the player is known to all four at trust 0.35 (rule c024cefd: group
  membership is otherwise decided at runtime).
- `test.tale.side <selector> <type>` fixes the ask an NPC makes today (a test override, never
  saved), so a game script does not depend on the hash.
- `test.tale.leak <selector>` makes the asker's secret leak now; it reports `tale.side.found_out`.

### 11.8 Work packages

| WP | content | done when |
|---|---|---|
| **S5-e1a** the ask and pay (KAR-558) | `IsGated` and the Entangled gate, the take-sides branch in `FindOffer`/`Accept`, §11.1's gates, the choice, `SideBook`, `side_pay` with `fund_war` and `tale.side.paid`, the effects (§11.4) and `ApplyGroupProperties`, `RivalGroupId`, the offer nodes | xUnit: gates (not Entangled, B disliked, A asked today), surfaced only at Entangled, the choice stable per day, `side_pay` effects per group, the decline is a refused favour |
| **S5-e1b** the secret (KAR-563) | the secret, the leak and its cost (§11.5), `sided_against_us`, `takes_sides`, `sided_against`, `test.tale.war/side/leak`, the pane node | xUnit: leak only within `LeakDays` and only with a rival, no draw without a secret, cost once per deed. Game script `tale-sides`: war, standing entangled, the player walks to A's member, pays, `test.tale.leak`, B's member greets with `sided_against`. Perf: stamp secrets on askers of the baked city, tick 7 days live, count leaks (target about half; tune `LeakChance`) |
| **S5-e2** drive and inform (KAR-564) | `rival_hangout` as pickup and destination, `InterruptNpc`, the drop-off raid and witnesses, the inform raid | xUnit for the destinations and the interrupt; the lift game script pattern with `test.tale.side … side_drive` |
| **S5-e3** fight (KAR-565) | the follow-one-NPC phase, `PlayerInteracted`, the target choice | xUnit for the target choice and completion; a game script with `test.player.punch` on the target |

### 11.9 Open points

- **The numbers** (B fear +0.1, A fear −0.05, tension +0.1, `fund_war` +0.2, 60 cash,
  `LeakChance` 0.5 over 7 days (measured, §11.5), `sided_against_us` −0.25) are first guesses, tuned in play and by
  S5-e1b's leak measurement.
- ~~Found out makes no grudge.~~ **Decided (owner, 2026-12-12):** B's fighters come after the
  traitor; `sided_against_us` counts as a grudge (§11.5), in S5-e1b.
- ~~One asker holds the secret.~~ Leaks proved too rare: the group holds it (§11.5, S5-e1b).

## 12. Close-out (2026-12-13, KAR-444)

All work packages are merged: S5-a (KAR-554), S5-b (KAR-555), S5-c (KAR-556), S5-d (KAR-557),
S5-e1a (KAR-558), S5-e1b (KAR-563), S5-e2 (KAR-564), S5-e3 (KAR-565). Game scripts in CI for S5:
`tale-ask`, `tale-rumour`, `tale-sides`, `tale-sides-drive`, `tale-sides-fight`.

**Measured again on `origin/master` at `4b5ee436`** (`OpportunityDensityPerfTests`, all 8 baked
medium scenarios in Ufyo, 400 street points per sampled hour, anonymous level; numbers unchanged
from S5-b, so S5-c…e moved nothing at that level, as intended):
- every point with any opportunity got at least one surfaced, at every hour, in every scenario;
- at least one surfaced 10:00-20:00: 73-76 % of street points (medium/0..7: 75, 76, 73, 76, 74,
  74, 75, 75 %); the misses are points where nobody within 100 m offers anything (KAR-503);
- mean opportunities within 100 m 1.0-2.5 (p90 3-5), latent share 3-25 %, highest at 16:00 and
  20:00; walk-ups and situations stay rare (means ≤ 0.05).

**Open after S5:**
- The owner's check in play (§6, last point): two or three markers in a busy street, not seven; a
  known NPC walks up now and then; the pane's line matches.
- The numbers of §11.9 and D3's walk-up rate are first guesses, tuned in play.
- Members of groups at war rarely meet, so the baked wars decay within 7 days (found in S5-e1b,
  logged on KAR-553); taking sides needs a war, so this decides how often it is offered.
- KAR-503 (how often NPCs need something, against the help's size) stays open (§7).
