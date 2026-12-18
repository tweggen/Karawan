using System;

namespace nogame.modules.fight;


/**
 * KAR-602 (combat C3, docs/tale/plans/proposed/TALE-FIGHT-STAGE-C.md §2.3): the player's guard -
 * how long the player has been blocking, and the flinch after a strike that landed.
 *
 *   - A block counts from the frame it starts (BlockingFor 0). Only a fresh press can parry: a
 *     block held through something that stopped it (a dodge, a drink, a flinch) resumes as an old
 *     block (ResumedFor), past the parry window - else holding block through a flinch would give a
 *     free parry on the next strike.
 *   - A flinch stops the player FlinchSeconds: no block, punch or dodge (WalkController reads
 *     IsFlinching for the last two).
 *
 * Pure, so xUnit links it; WalkController owns one (logical thread).
 */
public sealed class BlockGuard
{
    /**
     * The stopgap guard pose (plan §2.3, KAR-608): the player's Punch_RightHand held at this frame.
     * Chosen by looking at rendered frames (tools/render-clip-sheet.py): the right punch opens with
     * a boxing guard, both fists up before the chin, steady over frames 0-12; 5 is its middle.
     * Punch_LeftHand's opening (KAR-602 used its frame 14) is lopsided - one fist at the chin, the
     * other hand open by the chest.
     */
    public const ushort GuardFrame = 5;

    /** What a resumed block counts as: just past the parry window. */
    public const float ResumedFor = engine.tale.ConfrontationRules.ParryWindowSeconds + 0.05f;

    /** Seconds the player has been blocking; negative when not blocking. */
    public float BlockingFor { get; private set; } = -1f;

    public bool IsBlocking => BlockingFor >= 0f;

    public float FlinchLeft { get; private set; }

    public bool IsFlinching => FlinchLeft > 0f;

    /** The block control was released since the last block: the next block is a fresh press. */
    private bool _fresh = true;


    /**
     * One frame: <paramref name="held"/> is the block control (button or trigger),
     * <paramref name="mayBlock"/> whether nothing else forbids it now (dodging, drinking, in the
     * air, knocked out).
     */
    public void Tick(bool held, bool mayBlock, float dt)
    {
        if (dt > 0f) FlinchLeft = Math.Max(0f, FlinchLeft - dt);
        if (!held) _fresh = true;
        if (!held || !mayBlock || IsFlinching)
        {
            BlockingFor = -1f;
            return;
        }
        if (BlockingFor < 0f)
        {
            BlockingFor = _fresh ? 0f : ResumedFor;
            _fresh = false;
            return;
        }
        if (dt > 0f) BlockingFor += dt;
    }


    /** A strike landed: the guard drops and the player stops for FlinchSeconds. */
    public void Flinch()
    {
        FlinchLeft = engine.tale.ConfrontationRules.FlinchSeconds;
        BlockingFor = -1f;
    }


    public void Reset()
    {
        BlockingFor = -1f;
        FlinchLeft = 0f;
        _fresh = true;
    }
}


/**
 * KAR-602 (plan §2.3): a gamepad trigger read as a held button - held above half travel, released
 * again below ReleaseBelow, so a trigger resting near the threshold does not flicker. The left
 * trigger stays bound to `brake` (a control belongs to one action, BindingTable); on foot
 * WalkController reads it through this as block.
 *
 * Values are the bindings' trigger range, 0 (released) to 255 (fully pressed). Pure.
 */
public sealed class HeldTrigger
{
    public const int PressAbove = 127;
    public const int ReleaseBelow = 96;

    public bool IsHeld { get; private set; }


    /** Feed the trigger's value; returns IsHeld. */
    public bool Update(int value)
    {
        if (IsHeld) { if (value < ReleaseBelow) IsHeld = false; }
        else if (value > PressAbove) IsHeld = true;
        return IsHeld;
    }


    public void Reset() => IsHeld = false;
}
