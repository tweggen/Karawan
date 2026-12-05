### 2026-12-05 — KAR-539 (headless game H-d): KAR-528 done - the game itself is under test

- **What:** the documentation package of docs/roadmap/done/HEADLESS-GAME-SCRIPTS.md (moved from
  proposed/). TESTING_STRATEGY gains the game-script layer (what it covers, how to run it, what it
  found) and says CI runs it; CLAUDE.md's test section gets the command and replaces the warning
  that the conversation system and spawn operator are untested with where they are tested now;
  the lift and S3 plans note that their flows run headless in CI (the owner's in-game checks stay,
  for what a script cannot see).
- **KAR-528 in sum:** `Karawan --headless` (#242), test verbs and reported events (#244), nine game
  scripts in CI (#246, #250); on the way five bugs in the game found and fixed: KAR-534 (#245),
  KAR-535 (#247), KAR-536 (#248), KAR-537 (#249), KAR-538 (#251).
