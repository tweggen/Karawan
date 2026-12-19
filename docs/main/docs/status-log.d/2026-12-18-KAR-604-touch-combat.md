### KAR-604: touch controls for readable combat (combat C5, 2026-12-18)

Fifth package of combat stage C (plan `docs/tale/plans/proposed/TALE-FIGHT-STAGE-C.md` §2.5; epic
KAR-599).

- **Two new buttons on foot** (`WalkTouchButton`): block, left of attack, and dodge, below it.
  - Each pushes `INPUT_ACTION_PRESSED` / `_RELEASED` with its action, never a fake key.
  - Block pushes `block`, the right mouse button's action.
  - Dodge pushes a new `dodge` action, and its press dodges. It is the touch twin of a tap on run,
    because a single button cannot both run when held and dodge when tapped.
  - The icons (`models/osd/but_block.png`, `but_dodge.png`) are packed into the emissive atlas,
    which the Android build already ships.
- **Automatic lock-on on touch** (`LockOn.Auto`):
  - the first attacker within 15 m is locked, with no press;
  - when it goes down, the next one still fighting is locked;
  - a backup joining in front does not take the lock away.
- **Tap to switch:** a finger lifted within 0.4 s without moving (`TouchTap`) is handed to
  `WalkController`.
  - `WalkController` projects each participant's chest through the main camera and locks the one
    nearest the tap, if it is within 0.1 screen heights (`LockOn.ToScreen`, `PickOnScreen`).
  - The watcher sits below `ClickModule`, so a finger on a button never reaches it.
  - It only watches, so the sticks still get every finger.
- **Test verbs:**
  - `test.touchControls on` turns touch on; inject it before walk mode.
  - `test.touchButton <texture>:down|up` presses an on-screen button through its click factory.
- **Game script** `tale-touch` (CI lane A): the lock goes on by itself, the block button's guard
  takes a strike, and the dodge button dodges.
- **Tests:** `CombatTouchTests` covers:
  - the buttons' events; block and attack are bound actions;
  - the tap; picking on screen; the projection;
  - the automatic lock and the switch.
- **Not exercised end to end:** switching between two attackers by a tap. The game scripts have
  no fingers.
