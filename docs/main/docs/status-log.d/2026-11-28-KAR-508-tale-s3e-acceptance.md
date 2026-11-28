### 2026-11-28 — KAR-508 (TALE S3-e): acceptance, panel, docs

- **Acceptance** (`PlayerRequestAcceptanceTests`, runs in CI, 19 s): in Ufyo (4095 NPCs, shipped
  storylets, interactions and player requests), after twelve game hours an NPC from the real
  population asks for food from an "Eat" diner; the player accepts and delivers within the
  deadline; its trust goes to first contact + help (0.49), its hunger down by 0.5, `helped_me`
  and a favour are set, and the cluster's standing counts one favour direction. That `help`
  warms the requester's group's greeting is pinned by `GroupStandingTests`. At 18:00, 2,475 of
  4,095 NPCs would ask for food — the volume KAR-503 balances against help.
- The quest entity and the conversation are game-layer ECS: the TestRunner does not activate
  the root scene, so they are the owner's in-game check (pending).
- **Panel:** a request taken by the player shows "taken by the player" (claimer −2), not
  "unclaimed".
- **Docs:** ARCHITECTURE §7 (NPCs ask the player), REFERENCE (Player Requests, `tale.request.*`,
  offer props), QUEST_SYSTEM (request quests), the roadmap's §S3 notes on the waiting window
  (D3) and the favour record.
- S3 stays open for S3-d (KAR-507, the trust-gated lift); the stage plan moves to `done/` when S3
  closes.
