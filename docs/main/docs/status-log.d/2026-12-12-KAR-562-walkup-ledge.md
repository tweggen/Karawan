### KAR-562 — a walk-up broke off "blocked": the NPC had walked off a ledge (2026-12-12)

`tale-racket` failed in about one of four CI runs. In part 3 a gang member's walk-up broke off
"blocked" 5 m from the player, and no one else came.

**Found (CI run 48813419489, master, with KAR-560's blocker trace):** "NPC 121 walk-up loses sight
of the player 3.4 m away: a Static body without properties 0.9 m along, eye y 18.36 -> player
y 21.50". The walk-up had started with the NPC at y 20.69, and the player stood at about y 20.0. In
1.6 m of walking straight at the player, the NPC's floor (`PlayerApproach.FloorAt`) dropped 3.8 m: it
stepped off a ledge to the ground below. The floor probe starts 2 m above the walker, so from
there it could never find the way back up. The ledge's face was the static body that hid the
player. The walk-up and the fight's approach both walk straight, with no path, so either can do
this wherever a block edge or a deck lies between the NPC and the player.

**Fixed:**
- **Game:** `WalkUpBehavior` and `ConfrontBehavior` never step across a ledge. A step whose walking
  floor differs from the last one's by more than `PlayerApproach.MaxStep` (0.5 m: a kerb or a
  stair, never a block edge) ends the walk as `blocked`, traced "stops at a ledge" with both floors.
  An NPC no longer drops off a block edge or a bridge.
- **Test:** the verbs that walk the player up to an NPC (`test.tale.nearGang`, `approach`,
  `provoke`, `test.player.walkNear`) choose where to stand (`_approachDirection`). They try the side
  toward the player first, then 45-degree steps round the NPC, and take the first with no ledge on the
  straight line (`PlayerApproach.LedgeOnTheWay`, floor sampled every 0.25 m) and a clear sight line
  (`PlayerApproach.SightBlocker`, now shared with `SightLine`). Without one they warn and stand as
  before.
- xUnit `PlayerApproachTests` (the ledge rule with the CI numbers).
