using System;

namespace nogame.modules.fight;


/**
 * KAR-592 (docs/tale/plans/proposed/TALE-FIGHT-STRATEGIES.md §9.3, owner D10): the player's stamina
 * on foot - 100 points, regenerating 30/s once 0.6 s passed without spending. A punch costs 15,
 * a dodge 20 (KAR-601), a blocked strike 25 (KAR-602; blocking also stops regeneration).
 *
 *   - A punch is refused only at 0: with 5 left the punch is thrown and stamina drops to 0.
 *     A dodge the same.
 *   - Running costs nothing (KAR-610, owner: "let's make a difference" to the souls convention):
 *     the player runs as long as they like, and stamina regenerates while they do.
 *
 * Transient: never saved. Pure, so xUnit links it; PlayerStaminaModule owns the one instance and
 * ticks it. Not thread-safe by itself - the module and WalkController use it on the logical thread.
 */
public sealed class StaminaBudget
{
    public const float Max = 100f;
    public const float RegenPerSecond = 30f;
    /** Seconds without spending before stamina regenerates. */
    public const float RegenDelay = 0.6f;
    public const float PunchCost = 15f;
    /** KAR-601: one dodge (combat C2). */
    public const float DodgeCost = 20f;
    /** KAR-602: one strike taken on the guard (combat C3). */
    public const float BlockCost = 25f;
    public float Value { get; private set; } = Max;

    private float _sinceSpend = RegenDelay;


    /** Throw a punch: false, and nothing spent, at 0. */
    public bool TryPunch()
    {
        if (Value <= 0f) return false;
        _spend(PunchCost);
        return true;
    }


    /** KAR-601: dodge: false, and nothing spent, at 0. */
    public bool TryDodge()
    {
        if (Value <= 0f) return false;
        _spend(DodgeCost);
        return true;
    }


    /**
     * KAR-602: take a strike on the guard: false, and nothing spent, at 0 - the guard breaks.
     * With 10 left the block holds and stamina drops to 0.
     */
    public bool TryBlock()
    {
        if (Value <= 0f) return false;
        _spend(BlockCost);
        return true;
    }


    /** KAR-602: no regeneration this frame (the player is blocking); the delay starts over. */
    public void PauseRegen() => _sinceSpend = 0f;


    /** Let <paramref name="dt"/> seconds pass: regenerate once RegenDelay passed without spending. */
    public void Tick(float dt)
    {
        if (!(dt > 0f)) return;
        float before = _sinceSpend;
        _sinceSpend += dt;
        if (_sinceSpend <= RegenDelay) return;
        // Only the part of dt after the delay regenerates.
        float regenSeconds = Math.Min(dt, _sinceSpend - Math.Max(before, RegenDelay));
        Value = Math.Min(Max, Value + RegenPerSecond * regenSeconds);
    }


    /** Full again (the test verbs, so the game scripts never depend on stamina). */
    public void Refill()
    {
        Value = Max;
        _sinceSpend = RegenDelay;
    }


    private void _spend(float amount)
    {
        Value = Math.Max(0f, Value - amount);
        _sinceSpend = 0f;
    }
}
