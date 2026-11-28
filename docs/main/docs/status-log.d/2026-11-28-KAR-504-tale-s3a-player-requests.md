### 2026-11-28 — KAR-504 (TALE S3-a): NPCs ask the player — engine and reachability gate

- **What:** `models/nogame.player-requests.json`, a declared resource read through
  `engine.Assets` on first use (`TaleRegistryLoader`) — deliberately not a Mix include: a line in
  `nogame.json` would make every scenario bake look stale (Chushi checks its timestamp) and cost
  each machine an hour of re-baking scenarios that never read it; `PlayerRequests` with
  `TaleManager.FindPlayerOffer` / `AcceptPlayerOffer` / `DeclinePlayerOffer` /
  `CompletePlayerRequest` / `FailPlayerRequest`.
  - An offer comes from the NPC's need (role, property bounds, walking) or its own open pool
    request; an NPC's claim wins; an NPC already eating does not ask for food.
  - The player claims with `InteractionPool.PlayerClaimerId = −2` (−1 stays "abstract" /
    "unclaimed"); completion emits `request_fulfilled` with source −2.
  - Positions are captured at the offer (the spatial model goes with the cluster); accepting
    marks the requester, so completion works after its cluster depopulated.
  - Outcomes: success applies `help`, the requester's property changes and a favour
    (`player_fact.favour_done`); failure applies the new `let_down`; "Not now" keeps the NPC
    quiet for 120 game minutes (in memory).
  - `PlayerStandingLevel.Measure` now counts favour directions (distinct groups owing favours;
    refusals do not count). New interaction id `encourage` for S3-b.
  - `InteractionPool.EmitRequest` records the real emission time (`EmittedAt` was `timeout − 1 min`).
- **Gate (Ufyo, 4095 NPCs, 400 street points per hour, `PlayerOfferReachPerfTests`):**
  - First run, food from workers and drifters at hunger ≥ 0.45: **12 %**. Not visibility —
    2,300–2,900 NPCs are outside at any daytime hour (89–100 % ceiling) — but the hungry
    workers are indoors at work until evening.
  - Owner decision (2026-11-28, plan D7): food from any role at hunger ≥ 0.35, plus a second
    low-stakes type `lift_home` (a walking NPC with fatigue ≥ 0.4 asks to be driven home); gate
    judged 10:00–20:00 at 75 %.
  - Result: **80 %** from 10:00 to 20:00 (73 % from 08:00; 08:00 23 %, 09:00 55 %). By 19:00
    about 80 % of all NPCs would ask something — the volume KAR-503 balances against help.
- **Tests:** `PlayerRequestsTests` (16).
