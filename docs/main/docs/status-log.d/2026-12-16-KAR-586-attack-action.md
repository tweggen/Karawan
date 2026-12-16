### KAR-586: the attack is a bindable action, with a gamepad button (2026-12-16)

**Why:** combat plan B1 (`docs/tale/plans/proposed/TALE-FIGHT-STRATEGIES.md` §9.1). `InputController`
hard-wired the left mouse button to `<fire>`, and `<fire>` was not in `models/nogame.bindings.json`.
So the punch could not be rebound, and a gamepad had no attack at all.

**Change:**
- `nogame.bindings.json`: a new action `attack`, on `MouseButton:0` and `GamepadButton:RightBumper`.
- `InputController`: a mouse button press emits the action bound to it in the binding table
  (`LogicalOfMouseButton`). Nothing is hard-wired any more; unbound right and middle buttons keep
  their old `rmb`/`mmb`.
- `WalkController`: punches on `<attack>`. The touch fire button now pushes
  `INPUT_ACTION_PRESSED`/`_RELEASED` `attack`, not a logical button it made up (the CLAUDE.md
  input rule).
- `test.player.punch` presses `<attack>`.

**Found and fixed on the way: running on a gamepad never worked.** The `run` binding named
`GamepadButton:LeftShoulder`, but the SDL backend reports the left bumper as `LeftBumper`
(`Splash.OpenGL/Sdl3GamepadCodes.cs`). The binding now names `LeftBumper`. A saved user rebinding
file that still holds `LeftShoulder` keeps its dead binding; "Reset to defaults" clears it.

**Tests** (`ShippedBindingsTests`, `LogicalEventTests`):
- the left mouse button and RB both mean `attack`, and the mouse maps through the table;
- every gamepad button the shipped bindings name is one the platform emits, read from
  `Sdl3GamepadCodes.cs`. With `LeftShoulder` restored, this test fails.
