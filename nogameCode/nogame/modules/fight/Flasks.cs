using System;

namespace nogame.modules.fight;


/**
 * KAR-593 (docs/tale/plans/proposed/TALE-FIGHT-STRATEGIES.md §9.3, owner D9): the player's healing
 * flasks - the rules, pure, so xUnit links them.
 *
 *   - GameState.FlaskCharges / FlaskMax, both starting at 1, saved.
 *   - Every 100 cubes collected raise the maximum by one, up to 5. A new flask arrives empty: flasks
 *     refill only at a rest (cubes are plentiful and farmable from the ship - as a direct refill they
 *     would make flasks endless).
 *   - A drink heals 400 over 1 s and costs its charge at the start. It is refused while striking,
 *     knocked out, at full health or with no charge left; a hit interrupts it (the healing so far
 *     stays, the charge is spent).
 */
public static class Flasks
{
    public const int StartMax = 1;
    public const int CapMax = 5;
    public const int CubesPerFlask = 100;
    public const int Heal = 400;
    public const float DrinkSeconds = 1f;

    /** Pushed when a drink ends; code: the health it gave. */
    public const string EventDrank = "nogame.player.drank";
    /** Pushed when a drink is refused; code: why (Refusal's names). */
    public const string EventDrinkRefused = "nogame.player.drinkRefused";
    /** Pushed when a hit interrupts a drink; code: the health it gave so far. */
    public const string EventDrinkInterrupted = "nogame.player.drinkInterrupted";
    /** Pushed when collected cubes add a flask; code: "&lt;charges&gt;/&lt;max&gt;". */
    public const string EventFlaskAdded = "nogame.player.flaskAdded";


    /** The flask maximum <paramref name="cubes"/> collected cubes earn. */
    public static int MaxFor(int cubes) => Math.Min(CapMax, StartMax + Math.Max(0, cubes) / CubesPerFlask);


    /** The maximum after collecting up to <paramref name="cubes"/>: never lower than it was. */
    public static int RaisedMax(int currentMax, int cubes) => Math.Max(currentMax, MaxFor(cubes));


    public enum Refusal
    {
        None,
        Empty,
        FullHealth,
        Striking,
        Drinking,
        KnockedOut
    }


    /** Why a drink may not start now, or Refusal.None. */
    public static Refusal MayDrink(int charges, int health, int maxHealth, bool striking, bool drinking, bool knockedOut)
    {
        if (knockedOut) return Refusal.KnockedOut;
        if (drinking) return Refusal.Drinking;
        if (striking) return Refusal.Striking;
        if (charges <= 0) return Refusal.Empty;
        if (health >= maxHealth) return Refusal.FullHealth;
        return Refusal.None;
    }


    public static string NameOf(Refusal r) => r switch
    {
        Refusal.Empty => "empty",
        Refusal.FullHealth => "fullHealth",
        Refusal.Striking => "striking",
        Refusal.Drinking => "drinking",
        Refusal.KnockedOut => "knockedOut",
        _ => "none"
    };
}


/**
 * KAR-593: one drink in progress - 400 health spread evenly over 1 s, in whole points. Pure; the
 * FlaskModule ticks it on the logical thread and adds what Tick returns to the player's health.
 */
public sealed class FlaskDrink
{
    public bool IsDrinking { get; private set; }

    /** The health given so far by this (or the last) drink. */
    public int Healed { get; private set; }

    private float _elapsed;


    public void Start()
    {
        IsDrinking = true;
        Healed = 0;
        _elapsed = 0f;
    }


    /**
     * Let <paramref name="dt"/> seconds pass: the whole health points due now. <paramref name="finished"/>
     * is true in the step the drink completes - by then it has given exactly Flasks.Heal.
     */
    public int Tick(float dt, out bool finished)
    {
        finished = false;
        if (!IsDrinking || !(dt > 0f)) return 0;
        _elapsed = Math.Min(Flasks.DrinkSeconds, _elapsed + dt);
        int due = (int)MathF.Floor(Flasks.Heal * _elapsed / Flasks.DrinkSeconds);
        if (_elapsed >= Flasks.DrinkSeconds)
        {
            due = Flasks.Heal;
            IsDrinking = false;
            finished = true;
        }
        int now = due - Healed;
        Healed = due;
        return now;
    }


    /** A hit: the drink stops; what it gave stays. True if a drink was running. */
    public bool Interrupt()
    {
        if (!IsDrinking) return false;
        IsDrinking = false;
        return true;
    }
}
