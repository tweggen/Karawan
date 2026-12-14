### KAR-569: an NPC with no path no longer stands in the street as an untouchable ghost (2026-12-14)

**Why:** the game script `tale-sides-fight` timed out now and then on its last step - on CI for
#288, twice locally, and on master's CI after #289: `test.player.punch` threw three punches at
the fight's target, 0.80 m away and dead ahead (facing cos 1.00), and none landed.

**Cause:** the target was in an *indoor* stay while standing in the street. `StayAtStrategyPart`
hides an NPC staying inside a venue and gives it no behaviour, and contacts reach an NPC only
through its behaviour (`engine.physics.API` → `Behavior.Provider.OnCollision` →
`CitizenCollisionRouter`): the hand's contact went nowhere - no hit, no TALE `assault`, no lesson.
How it got there, in the two CI failures:
- #288 (before KAR-573): NPC 169 materialised mid-walk toward a social venue and froze in its
  destination's activity (the bug KAR-573 fixed) - for a venue an indoor one.
- master after #289: NPC 125 materialised mid-walk, found **no path** to its venue 526 m away
  (the start area's disconnected walking network, KAR-574) and "stayed" - but `_setupActivity`
  set up the destination's stay, indoor, where the NPC stood in the street.
The same holds for an NPC whose next storylet's place is unreachable. Such an NPC was invisible
and intangible in the street, until its stay ran out. The distance and the angle were never the
problem.

**Fix:**
- An NPC with no path stays outdoors where it stands, ready to talk
  (`TaleEntityStrategy._stayOutdoorsWhereItStands`, both no-path branches).
- `StayAtStrategyPart` shows an NPC again for the stay that hid it, not by the indoor flag: the
  flag can be set to outdoor for the next stay before the switch, and the NPC stayed hidden
  (`HoldForTest` did exactly that).
- New test verb `test.tale.hold <selector>` (test state, like a provoke): the NPC stands outdoors
  where it is for 60 s. A target that really is inside its venue still cannot be hit - in the
  game the player waits for it to come out - so `tale-sides-fight` holds its target first.
- The punch verb's trace names the target's visibility, indoor state and behaviour, so a miss
  explains itself. `TaleEntityStrategy.IsIndoors` reads the strategy, not visibility: any NPC
  out of its behaviour's range is hidden too.

**Measured:** 20 consecutive local runs of `tale-sides-fight`, all passed - ten with the hold, ten
more with the no-path fix too. In each of the latter, 5 to 8 NPCs had no path and now stand
outdoors where they would have stood hidden; the held target was in an outdoor stay (9) or walking
(1). Full game-script run: 19 of 19.
