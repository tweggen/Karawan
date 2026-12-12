## 2026-12-12 — TALE S5-e1a: the player is asked to take sides (KAR-558)

**Design.** Owner D5 (2026-12-12): taking sides is built now, as S5-e. Asks of four kinds (deliver
or drive, fight a named rival member, tell where the rival's people are, pay); only an Entangled
player is asked; the cost with the other group comes only if it finds out; helping one side tips
the war. Written as §11 of `docs/tale/plans/proposed/TALE-S5-SURFACING.md`; Fable review YELLOW
(13 findings: wrong fear exit, a grudge that `HoldsGrudge` would never see, the fight marker at the
door, pay riding a quest path, the new kind falling through every gate as low-stakes, interrupt
timing, the leak site lacking group data, the rival's id not carried by the quest, ...), then GREEN
(round 6). Split into four work packages: e1a here, e1b the secret (KAR-563), e2 drive and inform
(KAR-564), e3 fight (KAR-565).

**Built (e1a).**
- `kind: take_sides` in `nogame.player-requests.json`. `PlayerRequests.TakeSidesOffer` runs before
  every other offer: the NPC's group A has a rival B (`TaleManager.GetRival`, tension ≥ 0.5), the
  player is Entangled, B's standing ≥ 0.10 with someone in it knowing the player, the NPC passes the
  ask's gate (trust 0.3 / group standing 0.15), and A has not asked today (`SideBook`, in memory).
  One ask per (NPC, game day) by a stable hash (`SideRules.Choose`). Both sides of a war can ask.
- `IsGated` (trust-gated or take-sides) replaces `IsTrustGated` at the marker colour, the walk-up,
  the surfacing traits and the decline's refused favour; a take-sides ask is surfaced only at
  Entangled (`OpportunityTraits.TakeSides`).
- `side_pay`, the only shipped ask: 60 cash in the conversation through one event,
  `tale.side.pay` (`PlayerConversation.Pay` with new interaction `fund_war`, +0.2, a payment, not a
  bribe, never retold), then `CompleteTakeSides`: favour, and `TaleManager.ApplyWarEffects` - the
  rival's members fear +0.1, the own group's −0.05, the pair's tension +0.1; nothing when the rival
  is gone. Reports `tale.side.paid`.
- Dialogue: `offer_side_pay` (+ yes / short of cash / no) in the generic, routine and all five role
  scripts; props `npc.offer.rival_name`, `npc.offer.amount`.

**Not yet:** the secret and its cost (e1b) - so today paying costs nothing with the rival; the quest
asks (e2, e3). Like every other NPC-to-NPC property change in the live game, the fear given to a
group's members is lost for NPCs that are regenerated after their cluster depopulates.

**Open owner point:** being found out lowers trust but makes no grudge (`HoldsGrudge` needs a hit);
whether the rival's fighters should come after a player found out is the owner's call (§11.9).

**Gates:** xUnit 2668 pass, 53 fail (the known `engine.streets` set, as on master); new
`TakingSidesTests` (8 cases + content over the 7 scripts). TALE 133/133, bugfix pass, game scripts
14/14.
