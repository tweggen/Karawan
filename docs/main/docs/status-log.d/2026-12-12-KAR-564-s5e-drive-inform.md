## 2026-12-12 — TALE S5-e2: taking sides - drive a raider, scout the rival (KAR-564)

Plan §11.2/§11.4 of `docs/tale/plans/proposed/TALE-S5-SURFACING.md`; owner D5's "deliver/drive" and
"tell where the rival's people are".

**Built.**
- `side_drive` (drifters, the role that raids): the S3 lift quest to the rival group's hangout (≥ 150 m).
  On arrival the war effects and the secret apply, and the passenger gets `raid_rival` next through
  the new `TaleManager.InterruptNpc` (interrupt + `OnInterruptSet`; set in the completion, before the
  handover releases the NPC). Rival members who see the player at the drop-off (25 m, line of sight,
  `PlayerActionReporter.SeenBy`) find out at once (`seen_at_delivery`).
- `side_inform` (any role): the S3 delivery quest from the rival's hangout to the own group's; the
  war effects and the secret; the asker raids next if its role may.
- `PlayerRequests._sideOfferOf` builds the places (`rival_hangout` pickup, `rival_hangout` /
  `own_hangout` destinations); accepting fixes the rival (`PlayerRequest.RivalGroupId`), saved with the
  quest (`RequestQuestData.HasRivalGroup`/`RivalGroupId`; an older save pays the favour only). No pool
  request: no NPC could fulfil one.
- Dialogue `offer_side_drive`, `offer_side_inform`, `offer_side_quest_yes` in all seven scripts.
- `test.tale.war` now: the asker may be of any role (a drifter for a drive); its mate trusts the
  player 0.29, so only the asker asks; the rival's hangout is moved ≥ 200 m from the asker; the group
  view is refreshed at once (`RefreshGroupAggregates`), so `rival_hangout` resolves for the raid.
  `tale-sides` fixes its ask with `test.tale.side … side_pay` (the day's choice can now be a quest ask).
- Game script `tale-sides-drive.json` (CI lane A): a drifter walks up, asks to be driven to the
  rival's place, rides along, is handed back - and starts `raid_rival` there.

**Gates:** xUnit 2685 pass, 53 fail (the known `engine.streets` set, as on master; new drive/inform
cases in `TakingSidesTests`); TALE 133/133; bugfix pass; game scripts 16/16, and `tale-sides-drive`
3 more runs, all passing.
