### 2026-11-29 — KAR-507 (TALE S3-d): a desperate NPC who trusts the player asks for a lift

- **Owner decision (2026-11-29, plan D8):** the lift goes to the NPC's group's hangout ("my
  people"), or — without a group, or with the hangout within walking reach — to the nearest bar
  at least 150 m away ("a bar").
- **Data:** `help_request` in `models/nogame.player-requests.json` (first in offer order), the
  request `ask_for_help` emits: workers and drifters with desperation ≥ 0.5; gate trust ≥ 0.3 or
  group standing ≥ 0.15; quest `lift` (pickup where it stands), 90 minutes; success `help`,
  anger −0.2, a favour; decline `refused_me` (−0.08, new player-only id). New need key
  `desperation`, gate `trust_min` / `group_standing_min`, `deliver_to: "hangout_or_bar"` with
  `deliver_min_distance`.
- **Engine:** `PlayerRequests.PassesGate` (offers and accepts), the destination rule, and refusing
  a trust-gated request sets `player_fact.favour_refused` (trust only, not a favour direction).
  `PlayerOffer.DeliverPhrase` → prop `npc.offer.destination`.
- **Conversation:** `offer_help` in the five scripts, before food and lift: "I'm in a bad way.
  Could you get me to {my people / a bar}?" → "Get in." / "I can't." ("Right. Figures.").
- **Quest:** the S3-c request quest, title "Someone in trouble".
- **Tests:** `PlayerRequestsTests` (+4: the gate by trust and by group standing, hangout vs bar
  and the walking-reach rule, refusal, completion), `ConversationOfferTests` (offer_help routing
  and events).
