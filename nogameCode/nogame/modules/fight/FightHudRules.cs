using System;

namespace nogame.modules.fight;


/**
 * KAR-590 (docs/tale/plans/proposed/TALE-FIGHT-STRATEGIES.md §3.6, owner D5): what the fight HUD
 * shows, and for how long - pure, so xUnit links it without the game.
 */
public static class FightHudRules
{
    /** A bar stays this long after its fight ended, so the player sees the knock-down (seconds). */
    public const float LingerSeconds = 3f;

    /** The bars refresh at most this often (seconds): 10 times a second. */
    public const float RefreshInterval = 0.1f;

    /** OSDText.GaugeValue's full width. */
    public const ushort FullGauge = 4095;

    /** The player's health at full (GameState.Health), for the player's own bar. */
    public const float PlayerMaxHealth = 1000f;


    /**
     * The gauge for <paramref name="value"/> of <paramref name="max"/>. Above 0 it never rounds down
     * to an empty bar (OSDText draws no gauge at 0), so one health point left still shows.
     */
    public static ushort GaugeOf(float value, float max)
    {
        if (!(max > 0f) || !(value > 0f)) return 0;
        float share = Math.Clamp(value / max, 0f, 1f);
        return (ushort)Math.Max(1, (int)MathF.Round(share * FullGauge));
    }


    /** Is a bar whose fight ended <paramref name="sinceEnd"/> seconds ago still shown? (Negative: the fight runs.) */
    public static bool StillShown(float sinceEnd) => sinceEnd < LingerSeconds;
}
