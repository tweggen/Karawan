### KAR-600: NPC strikes wind up visibly before they land (combat C1, 2026-12-18)

First package of combat stage C, readable combat (plan `docs/tale/plans/proposed/TALE-FIGHT-STAGE-C.md`,
epic KAR-599). Until now an NPC's strike was tested 0.1 s after it started, too soon to see it coming.

- **The wind-up, 0.5 s:** the punch clip's frames 0-15, scrubbed over 0.4 s, then the cocked fist
  held for 0.1 s. The attacker turns to the player while it draws back and commits once the fist is
  cocked.
  - Frames 0-15 had never been shown: both the NPC and the player start the clip at 15.
  - **Measured, not assumed:** the baked `Punch_RightHand` clip has 47 frames. A throwaway probe
    loaded it through the FBX loader and followed the `Wrist_R` bone: the wrist travels one way
    from frame 0 to frame 15, turns there, and reaches full extension around frame 33. So frames
    0-15 are the draw-back, and frame 15 is the cocked fist the arm comes forward from.
- **Then the strike:** the clip from frame 15, the hit tested 0.1 s in, as before. Back to idle
  0.4 s later. The next strike comes 1.8 s after the last one started (1.2 s before).
- **A punch that lands during the wind-up** breaks the strike off and staggers the attacker. That
  was already the rule; now there is a window worth aiming for.
- **Events:** new `tale.confront.windup` at the start of the wind-up. `tale.confront.strike` now
  comes when the arm comes forward. `tale-confront` expects windup, then strike, then the player's
  hit.
- **Engine:** `AnimationState` gains a held flag (`Hold(frame)`): the `AnimationSystem` does not
  advance a held clip, and `SetAnimation` releases it. The playback rule moved from the system into
  `AnimationState.Advance`, so it is tested without an engine (`AnimationStateHoldTests`). The
  strike's phases are pure (`ConfrontationRules.StepAt`, `IsContactDue`, `WindUpFrame`,
  `TracksPlayer`; `ConfrontationRulesTests`).
- **Attack tokens:** a strike holds its token for 1.0 s instead of 0.5 s, so two attackers
  alternate more slowly.
