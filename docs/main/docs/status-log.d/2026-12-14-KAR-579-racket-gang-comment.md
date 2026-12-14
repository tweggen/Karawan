### KAR-579: tale-racket no longer claims the start city has no gang (2026-12-14)

**Why:** the comments on `test.tale.nearGang make` (`tale-racket.json`, `TestVerbsModule._onNearGang`)
still said the start city has no criminal group, measured during KAR-548. KAR-549 made every
scenario bake end with a gang, and the stale comment misled an answer to the owner.

**Change:** comments only. The test still makes a gang, as declared test state, for the real
reasons: the city's gang need not have a ready, lone fighter near the player in time, and part 2
needs a second gang, which no bake guarantees.
