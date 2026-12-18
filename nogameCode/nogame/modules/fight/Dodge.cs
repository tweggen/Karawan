using System;

namespace nogame.modules.fight;


/**
 * KAR-601 (combat C2, docs/tale/plans/proposed/TALE-FIGHT-STAGE-C.md §2.2, owner E2): one button
 * runs and dodges. Released within TapSeconds of the press it is a tap - a dodge; held longer the
 * player runs, from the moment it has been held TapSeconds.
 *
 * Pure, so xUnit links it; WalkController owns one and feeds it the run control's press and
 * release (logical thread).
 */
public sealed class RunTap
{
    /** A release this soon after the press is a tap (seconds). */
    public const float TapSeconds = 0.25f;

    private bool _held;
    private float _heldFor;

    /** Held long enough to run. */
    public bool IsRunning => _held && _heldFor >= TapSeconds;


    public void Press()
    {
        if (_held) return;   // a repeated press while held changes nothing
        _held = true;
        _heldFor = 0f;
    }


    /** Released: true when this was a tap - the caller dodges. */
    public bool Release()
    {
        if (!_held) return false;
        _held = false;
        return _heldFor < TapSeconds;
    }


    public void Tick(float dt)
    {
        if (_held && dt > 0f) _heldFor += dt;
    }


    /** Forget a press (the walk module deactivated with the button down). */
    public void Reset()
    {
        _held = false;
        _heldFor = 0f;
    }
}


/**
 * KAR-601 (combat C2): the player's dodge - a dash of DashDistance over DashSeconds, invulnerable
 * for the first InvulnerableSeconds. It costs StaminaBudget.DodgeCost and is refused at 0, like a
 * punch. No second dodge until one ends.
 *
 * Pure (time only: the dash's direction and the walk's floor and collision rules are
 * WalkController's), so xUnit links it.
 */
public sealed class Dodge
{
    public const float DashDistance = 3f;
    public const float DashSeconds = 0.4f;
    public const float InvulnerableSeconds = 0.3f;

    /** Metres per second while dashing. */
    public const float DashSpeed = DashDistance / DashSeconds;

    /** Seconds since the dodge started; negative when not dodging. */
    public float Elapsed { get; private set; } = -1f;

    public bool IsDodging => Elapsed >= 0f;

    /** An NPC strike tested now misses (plan §2.4b). */
    public bool IsInvulnerable => Elapsed >= 0f && Elapsed < InvulnerableSeconds;


    /**
     * Start a dodge: false, and nothing spent, while one is under way or when
     * <paramref name="stamina"/> is at 0. A null budget (no stamina module) never refuses.
     */
    public bool TryStart(StaminaBudget stamina)
    {
        if (IsDodging) return false;
        if (stamina != null && !stamina.TryDodge()) return false;
        Elapsed = 0f;
        return true;
    }


    /** Let <paramref name="dt"/> seconds pass; the dodge ends DashSeconds after it started. */
    public void Tick(float dt)
    {
        if (!IsDodging || !(dt > 0f)) return;
        Elapsed += dt;
        if (Elapsed >= DashSeconds) Elapsed = -1f;
    }


    public void Reset() => Elapsed = -1f;
}
