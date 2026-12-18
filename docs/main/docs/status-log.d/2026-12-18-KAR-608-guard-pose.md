### KAR-608: the guard pose, chosen by looking at rendered frames (combat C3 follow-up, 2026-12-18)

KAR-602 held the player's `Punch_LeftHand` at frame 14 as the guard. That frame was picked from
the clip's motion, not by looking, as plan `TALE-FIGHT-STAGE-C.md` §2.3 asks.

- **New tool `tools/render-clip-sheet.py`:** renders a clip on a character as a contact sheet,
  with Blender headless (5.0's own FBX importer). Each tile is labelled with the game's baked frame.
  - **Renders on the CPU (Cycles).** Workbench and EEVEE crash without a usable GPU (EGL on
    nouveau).
  - **Character bones copy the clip bones' world transforms**, as the bake does. Applied relative
    to the character's rest pose, the clip's action distorts it, because the clip's rest pose
    differs.
  - **Baked frame f is action frame f/60 × 24.** The polyperfect punches are keyed to frame 201,
    but the game plays only their first 1.42 s, so the caller passes `--baked-frames`.
  - **Needs** `blender`, `python3-numpy` and `python3-pil` (Ubuntu packages; numpy for Blender's
    FBX importer, Pillow for the sheet). Blender's Python ignores `PYTHONPATH`;
    `KARAWAN_BLENDER_PYPATH` points it at packages installed elsewhere.
- **The guard is now `Punch_RightHand` frame 5** (`BlockGuard.GuardFrame`), not the left punch.
  - The right punch opens with a boxing guard: both fists up before the chin, steady over frames
    0-12.
  - The left punch's opening is lopsided: one fist at the chin, the other hand open by the chest.
  - The candidates are in `docs/tale/plans/proposed/img/KAR-608-guard-candidates.png`.
- **Found for C1 and C6:** the right punch's frames 0-12 are that steady guard, not a draw-back.
  The arm starts forward around 15 and is fully out around 21-24. So C1's wind-up reads as
  "raises the fists and holds them". It is still a tell, but C6 should judge clips with a real
  wind-up, and this tool can render them.
- **How the importer reads a clip is now written down**, in `docs/main/docs/architecture/ANIMATION.md`
  (linked from the architecture index and PIPELINE.md). Measured on the shipped clips:
  - **24 ticks per second.** The left punch has ticks −2 and 1..34, which is 85 frames.
  - **Key times wrap into the clip's length.** The last key becomes frame 0. The punches' extra
    key at tick −2 lands next to a real key; it is harmless and not fixed.
  - **Rest-frame removal finds nothing in polyperfect clips.**
  - **The bake walks the model's node tree** with the clip's local keys.
  - **`CpuFrames` hold the parent joint's transform,** not the named bone's own.
