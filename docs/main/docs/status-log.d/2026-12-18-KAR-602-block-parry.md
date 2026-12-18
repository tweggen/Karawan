### KAR-602: block, parry, riposte and flinch on foot (combat C3, 2026-12-18)

Third package of combat stage C (plan `docs/tale/plans/proposed/TALE-FIGHT-STAGE-C.md` §2.3, §2.4b;
owner decisions E3 and E5 as recommended; epic KAR-599).

- **Block:** hold the right mouse button (the new `block` binding) or, on foot, the left trigger.
  - The trigger stays bound to `brake`: a control belongs to one action. `WalkController` reads it
    as a held button through `HeldTrigger`: held above 127 of 255, let go below 96.
  - Behind the guard the player walks at half speed and keeps their facing. They cannot run,
    punch or start a drink, and stamina does not regenerate.
  - A strike from within ±70° of the player's facing costs 25 stamina and no health
    (`tale.confront.blocked`).
  - At 0 stamina the guard breaks (`tale.confront.guardBroken`): the strike lands in full. A block
    with less than 25 left still holds, as punches and dodges are refused only at 0.
- **Parry:** a covering block started at most 0.2 s before the strike's hit test.
  - It costs nothing, and the attacker staggers 1.2 s (`tale.confront.parried`).
  - Only a fresh press parries (`BlockGuard`). A block held through a dodge, drink or flinch comes
    back as an old one, else a flinch would hand out a free parry.
- **Riposte:** the first punch that lands in a parry's stagger does double damage
  (`tale.confront.riposte`, `FightHealthRules.AfterPunch` factor 2). A punch no longer cuts a
  longer stagger short.
- **Flinch:** a strike that lands, unblocked and undodged (or through a broken guard), stops the
  player 0.3 s: no walking, punch, dodge or block. `ConfrontBehavior` asks for it through
  `PlayerGuard.RequestFlinch`.
- **Guard pose (stopgap):** `Punch_LeftHand` held at frame 14, the end of its draw-back.
  - **Not yet chosen by looking**, as the plan wants. A probe of the clip's bone positions gave
    implausible numbers.
- **Test verb** `test.player.block`: `on`, `off`, and `parry`, which is timed against the next
  wind-up.
- **Game script** `tale-guard` (new, in CI lane B):
  - four blocked strikes, then a guard break and a hit;
  - a parry and a riposte, 500 to 300 fight health on the HUD.
  - Measured locally: the parry's block started 0.12 s before the hit test.
- **Tests:**
  - `GuardTests`: the outcome table, the 70° cover, stamina, the fresh-press rule, the flinch, the
    trigger hysteresis and the riposte damage.
  - `ShippedBindingsTests`: RMB is `block`, and the left trigger stays `brake`.
