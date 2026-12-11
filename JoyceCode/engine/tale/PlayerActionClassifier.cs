using engine.physics;

namespace engine.tale;

/// <summary>A world action of the player against an NPC, as a contact reveals it.</summary>
public enum PlayerAction
{
    None,
    Assault,
    RunOver,
    /** TALE S4b (KAR-546): a punch at an NPC that attacked first - self-defence, not an assault. */
    DefendSelf,
    /** S4b: the outcome of a confrontation, applied to the attacker. */
    BeatPlayer,
    LostToPlayer,
    FightBrokenOff
}


/// <summary>
/// TALE S1-b: what a contact on an NPC means, from the layers of the other
/// body. A player weapon (melee or bullet) is an assault, the player's
/// vehicle is a run-over; NPC vehicles, NPC weapons and anything else are
/// not the player's doing. If a body carries both player bits, the run-over
/// wins as the graver act. Whether the ship was fast enough to count is the
/// caller's check (S1-d).
/// </summary>
public static class PlayerActionClassifier
{
    public static PlayerAction Classify(CollisionProperties.Layers otherLayers)
    {
        if ((otherLayers & CollisionProperties.Layers.PlayerVehicle) != 0) return PlayerAction.RunOver;
        if ((otherLayers & CollisionProperties.Layers.PlayerWeapon) != 0) return PlayerAction.Assault;
        return PlayerAction.None;
    }


    /// <summary>
    /// TALE S1-d: the player's ship must have been at least this fast (m/s) before
    /// the contact for it to be a run-over; a parked or creeping ship only touches.
    /// </summary>
    public const float RunOverMinSpeed = 4f;


    /// <summary>
    /// TALE S1-d: what a contact means once the ship's speed is known. A player
    /// weapon is an assault; the player's vehicle is a run-over only at
    /// <see cref="RunOverMinSpeed"/> or faster (measured before the contact,
    /// since the post-solve velocity may already be reduced); NPC vehicles and
    /// weapons are none.
    /// </summary>
    public static PlayerAction Attribute(CollisionProperties.Layers otherLayers, float playerVehicleSpeed)
    {
        var action = Classify(otherLayers);
        if (action == PlayerAction.RunOver && playerVehicleSpeed < RunOverMinSpeed)
            return (otherLayers & CollisionProperties.Layers.PlayerWeapon) != 0 ? PlayerAction.Assault : PlayerAction.None;
        return action;
    }


    /// <summary>
    /// KAR-560: whether a vehicle contact knocks the NPC over (a crash). An NPC car does; the
    /// player's ship only at <see cref="RunOverMinSpeed"/> or faster. A parked or creeping ship
    /// only touches (S1-d), and the NPC steps aside as from the player's body: measured, 45 of 47
    /// ship contacts in paired game scripts came at 1.2 m/s or less - NPCs walking into the parked
    /// ship, falling as if run over, and a fight ending on it.
    /// </summary>
    public static bool KnocksOver(CollisionProperties.Layers otherLayers, float playerVehicleSpeed)
    {
        if ((otherLayers & CollisionProperties.Layers.NpcVehicle) != 0) return true;
        return (otherLayers & CollisionProperties.Layers.PlayerVehicle) != 0
               && playerVehicleSpeed >= RunOverMinSpeed;
    }


    /// <summary>The interaction type id that applies the action, or null for None.</summary>
    public static string InteractionId(PlayerAction action) => action switch
    {
        PlayerAction.Assault => "assault",
        PlayerAction.RunOver => "run_over",
        PlayerAction.DefendSelf => "defend_self",
        PlayerAction.BeatPlayer => "beat_player",
        PlayerAction.LostToPlayer => "lost_to_player",
        PlayerAction.FightBrokenOff => "fight_broken_off",
        _ => null
    };
}
