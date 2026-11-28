### 2026-11-28 — KAR-505 (TALE S3-b): the NPC asks in conversation

- **Props** (`TaleNarrationBindings.InjectNpcProps`): `npc.offer.type` and `npc.offer.pickup` from
  `TaleManager.FindPlayerOffer`, and `player.has_delivery` while a request quest runs (then no
  offer is looked up). `ClearNpcProps` resets them; the offer is kept as `CurrentOffer` for the
  handlers.
- **Events** (`TaleModule`): `tale.request.accept` (param `request`, must match the offer) hops to
  the logical thread, accepts the offer and starts the request quest
  (`RequestQuestModule.StartAsync`, S3-c); `tale.request.decline` keeps the NPC from asking again
  for two game hours. TaleModule now depends on `RequestQuestModule`.
- **Scripts:** the offer branch in `tale.generic`, `tale.tag.routine` and `tale.role.merchant`
  right after `hostile`, and first in `tale.role.worker` / `tale.role.drifter` (no `hostile`
  there); nodes `offer_food` ("I'm starving and can't get away. Could you bring me something
  from the diner?" → "I'll get it." / "Not now."), `offer_lift` ("Could you give me a lift
  home?" → "Get in." / "Not now."), and their answers.
- **KAR-495 resolved:** the desperate merchant's "I'll put in a word for you around here." applies
  `encourage` (+0.03) instead of `help` (+0.4); the full help is earned by fulfilling a request.
- **Chushi:** the scenario up-to-date check now watches only the storylets directly in
  `models/tale` — what `StoryletLibrary.LoadFromDirectory` reads (not recursive). The conversation
  scripts never reach the bake; watching them made every dialogue edit cost each machine an hour
  of re-baking. Verified: after this change the nogame build re-baked models and animations (new
  baker, KAR-501) and skipped all 13 scenarios.
- **Tests:** `ConversationOfferTests` (16: routing in five scripts, hidden while a quest runs,
  hostile wins, offer nodes' events, encourage); `PlayerConversationTests` updated for
  encourage. xUnit 2380 + the 26 known KAR-461 failures; TALE 133/133.
- **Not yet seen in a running game** (a session is needed to reach the root scene): the owner's
  check is part of S3-e.
