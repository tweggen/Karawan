using System.Numerics;
using engine;
using engine.news;
using engine.physics;
using static engine.Logger;

namespace nogame.characters.citizen;

/**
 * Single source of truth for classifying collisions an NPC's physics
 * body receives and translating them into NPC-strategy events.
 *
 * Five NPC behaviors (WalkBehavior, IdleBehavior, RecoverBehavior,
 * TaleWalkBehavior, TaleConversationBehavior) used to each carry their
 * own copy of the same flag-test logic. This class is the one place
 * the rules live.
 *
 * Weapon contact -> HitEvent (NPC strategy reacts by fleeing).
 * Vehicle contact -> CrashEvent (NPC strategy reacts by recovering) - an NPC car, or the
 *   player's ship at run-over speed (KAR-560).
 * Pure player-body contact, or the player's ship parked or creeping -> BumpEvent (NPC navigator
 *   side-steps).
 *
 * When more than one bit is set (e.g. a player weapon also carries the
 * PlayerCharacter bit -- not the current configuration, but defensive),
 * Hit/Crash take precedence and the bump is suppressed.
 *
 * TALE S1-d: a Hit or Crash the player caused carries Code = PlayerCode —
 * a player weapon, or the player's ship at run-over speed (measured before
 * the contact, PlayerVehicleSpeed). The NPC's strategy reports it.
 */
internal static class CitizenCollisionRouter
{
    /// <summary>Event code of a Hit or Crash the player caused (S1-d).</summary>
    public const string PlayerCode = "player";

    private static readonly Dc _dc = Dc.TaleEntity;


    public static bool IsWeapon(CollisionProperties other) =>
        other != null
        && 0 != (other.SolidLayerMask & CollisionProperties.Layers.AnyWeapon);

    public static bool IsVehicle(CollisionProperties other) =>
        other != null
        && 0 != (other.SolidLayerMask & CollisionProperties.Layers.AnyVehicle);

    /** KAR-560: a vehicle contact that knocks the NPC over - not the player's ship parked or creeping. */
    public static bool KnocksOver(CollisionProperties other) =>
        IsVehicle(other)
        && engine.tale.PlayerActionClassifier.KnocksOver(
            other.SolidLayerMask, nogame.modules.playerhover.PlayerVehicleSpeed.Recent);

    public static bool IsPlayerCharacter(CollisionProperties other) =>
        other != null
        && 0 != (other.SolidLayerMask & CollisionProperties.Layers.PlayerCharacter);


    public static void Dispatch(CollisionProperties me,
                                CollisionProperties other,
                                Vector3 contactNormal)
    {
        if (me == null || other == null) return;
        var q = I.Get<EventQueue>();

        bool isWeapon = IsWeapon(other);
        float shipSpeed = nogame.modules.playerhover.PlayerVehicleSpeed.Recent;
        // KAR-560: a parked or creeping player ship touches, it does not knock over.
        bool isVehicle = KnocksOver(other);
        bool isSlowShip = IsVehicle(other) && !isVehicle;
        var action = engine.tale.PlayerActionClassifier.Attribute(other.SolidLayerMask, shipSpeed);

        if (isWeapon)
        {
            q.Push(new Event(EntityStrategy.HitEventPath(me.Entity),
                action == engine.tale.PlayerAction.Assault ? PlayerCode : ""));
        }
        if (isVehicle)
        {
            // KAR-560: which vehicle - a fight ends on any of them, and with traffic off one still came.
            if (DebugFilter.Is(_dc))
            {
                string what = other.Entity.IsAlive && other.Entity.Has<engine.joyce.components.EntityName>()
                    ? other.Entity.Get<engine.joyce.components.EntityName>().Name : "?";
                Trace(_dc, $"Crash on {me.Name}: vehicle '{other.Name}' ({what}, {other.DebugInfo}), layers {other.SolidLayerMask}, player ship speed {shipSpeed:F1}.");
            }
            q.Push(new Event(EntityStrategy.CrashEventPath(me.Entity),
                action == engine.tale.PlayerAction.RunOver ? PlayerCode : ""));
        }
        if (!isWeapon && !isVehicle && (isSlowShip || IsPlayerCharacter(other)))
        {
            q.Push(new BumpEvent(
                EntityStrategy.BumpEventPath(me.Entity),
                contactNormal));
        }
    }
}
