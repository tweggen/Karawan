### 2026-11-30 — KAR-514, KAR-513 (b, d): a request shows what it brings and how long is left

- **KAR-514:** every accepting choice shows the benefit, e.g. "I'll get it. (+0.34 trust · the
  Yellowjackets will hear of it · a favour owed)". `PlayerRequests.BenefitOf` reads the trust
  gain as it would be applied now (`PlayerInteractions.PreviewTrustDelta`: repeat scale inside
  help's cooldown and the 1 − trust flattening, nothing applied, the cooldown not advanced), the
  requester's group by name, and the favour. No money (S3 D5). Prop `npc.offer.benefit`.
- **KAR-513 (b):** the lift passenger no longer says "I'll wait right here" — "Thanks. Let's go." /
  "You're a star. My place isn't far."
- **KAR-513 (d):** a running request quest shows its countdown under the compass in game time,
  like the HUD clock ("Food delivery: 2h 05m left"), red in its last 15 minutes, gone when the
  quest ends (`RequestQuestRules.CountdownText`, `RequestQuestStrategy`).
- **KAR-513 (a)** (Space instead of E to accept): the ticket was written before KAR-511 reached the
  owner's build; by the code, E (and controller Y, the same `interact` action) chooses since
  KAR-511, and on Android the options are tapped. Open for the owner's confirmation. **(c)** (the
  passenger follows the player) needs its own plan.
- **Tests:** `PlayerRequestsTests` (+2), `RequestQuestDataTests` (+1), `ConversationOfferTests`
  (benefit on every accepting choice, no waiting lift). xUnit outside `engine.streets` 1379; TALE
  133/133.
