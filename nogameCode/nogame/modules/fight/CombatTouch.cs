using System.Collections.Generic;
using System.Numerics;
using engine.news;

namespace nogame.modules.fight;


/**
 * KAR-604 (combat C5, docs/tale/plans/proposed/TALE-FIGHT-STAGE-C.md §2.5): the on-foot touch
 * controls for readable combat.
 *
 *   - Two buttons, dodge and block (WalkTouchButton). Each pushes INPUT_ACTION_PRESSED / _RELEASED
 *     with its action, never a fake key (the CLAUDE.md input rule). Block is the action the right
 *     mouse button is bound to; dodge is the touch twin of a tap on run, which a button cannot be
 *     (a tap and a hold on one button would both have to mean something).
 *   - No lock-on button: on touch the lock is automatic (LockOn.Auto) and a tap on another attacker
 *     switches to it (TouchTap, LockOn.PickOnScreen). Five buttons do not fit.
 *
 * Pure, so xUnit links it.
 */
public static class CombatTouch
{
    /** The action the block button pushes - the one the right mouse button is bound to. */
    public const string BlockAction = "block";

    /** The action the dodge button pushes; WalkController starts a dodge on its press. */
    public const string DodgeAction = "dodge";

    /** The action the attack button pushes (KAR-586). */
    public const string AttackAction = "attack";

    public const string BlockButton = "but_block.png";
    public const string DodgeButton = "but_dodge.png";

    /** The event a combat button pushes when pressed or released. */
    public static Event ButtonEvent(string action, bool isPressed)
        => new(isPressed ? Event.INPUT_ACTION_PRESSED : Event.INPUT_ACTION_RELEASED, action);


    /** Whether the touch controls are on (as WalkTouchButton and HoverTouchButton decide). */
    public static bool IsTouch()
        => engine.GlobalSettings.Get("debug.option.forceTouchInterface") == "true"
           || engine.GlobalSettings.Get("splash.touchControls") == "true";
}


/**
 * KAR-604: a finger put down and lifted again soon, without moving, is a tap - which may pick a
 * fight participant to lock on to. A finger that moved is a look or a move, not a tap. Positions are
 * the finger events' 0..1 screen fractions; times are seconds.
 */
public sealed class TouchTap
{
    /** A finger that moved further than this (screen fractions) is no tap. */
    public const float MaxMove = 0.03f;

    /** A finger held longer than this is no tap. */
    public const float MaxSeconds = 0.4f;

    private readonly Dictionary<uint, (Vector2 At, float Since, bool Moved)> _down = new();


    public void Press(uint finger, Vector2 at, float now) => _down[finger] = (at, now, false);


    public void Move(uint finger, Vector2 at)
    {
        if (_down.TryGetValue(finger, out var d) && Vector2.Distance(d.At, at) > MaxMove)
            _down[finger] = d with { Moved = true };
    }


    /** The finger was lifted: the tap's position if it was one. */
    public Vector2? Release(uint finger, Vector2 at, float now)
    {
        if (!_down.Remove(finger, out var d)) return null;
        if (d.Moved || Vector2.Distance(d.At, at) > MaxMove || now - d.Since > MaxSeconds) return null;
        return d.At;
    }


    public void Reset() => _down.Clear();
}
