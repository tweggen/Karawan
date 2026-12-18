using System.Numerics;

namespace nogame.characters.citizen;


/**
 * KAR-589: what one fight of an NPC's keeps across its parts. The tactic may move the NPC between
 * `engage` and `hold` every FightTactics.RethinkSeconds; each part has a behaviour of its own, and
 * this is what they hand over - where the NPC stands, the notice, the 30 s strike clock, the strike
 * rhythm, the stagger - so a change of part is not a fresh start. FightStrategy owns it and resets
 * it when the fight starts.
 */
internal sealed class FightState
{
    public bool Placed;
    public Vector3 Position;
    public Quaternion Orientation = Quaternion.Identity;
    /** KAR-562: the floor under the last step; NaN until measured. */
    public float Floor = float.NaN;
    public readonly SightLine Sight = new();

    /** Since the fight started. */
    public float Elapsed;
    public bool Noticed;
    /** Since the last strike started (the 30 s timeout counts from it). */
    public float SinceStrike;
    /** Until the next strike may start. */
    public float NextStrikeIn;
    public float StaggerLeft;
    /** KAR-602: staggering from a parry - the player's next landed punch is a riposte. */
    public bool RiposteOpen;
    /** The player's last punch that landed on this NPC, so one punch counts once. */
    public int LastPunch = -1;
    /** Since the tactic was last asked. */
    public float SinceThink;


    public void Reset()
    {
        Placed = false;
        Position = default;
        Orientation = Quaternion.Identity;
        Floor = float.NaN;
        Sight.Reset();
        Elapsed = 0f;
        Noticed = false;
        SinceStrike = 0f;
        NextStrikeIn = 0f;
        StaggerLeft = 0f;
        RiposteOpen = false;
        LastPunch = -1;
        SinceThink = 0f;
    }
}
