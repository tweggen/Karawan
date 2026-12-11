using System.Numerics;
using DefaultEcs;
using engine;
using engine.physics;

namespace nogame.characters.citizen;


/**
 * What an NPC walking up to the player needs, shared by the confrontation (KAR-541) and the
 * walk-up (KAR-548): the walking floor and a line of sight to the player.
 */
internal static class PlayerApproach
{
    /** The walking floor, as the walker finds it: a built surface below, else the terrain. */
    public static float FloorAt(in Vector3 at, in Entity self)
    {
        float terrain = I.Get<engine.world.MetaGen>().Loader.GetWalkingHeightAt(at);
        float? surface = HoverSurfaceProbe.SurfaceBelow(I.Get<engine.physics.API>(), at, self);
        return HoverSurfaceProbe.WalkingFloorHeight(terrain, surface);
    }
}


/**
 * A ray at eye height toward the player, four times a second; anything static in between (a
 * building, the terrain) blocks it. <see cref="BlockedFor"/> says for how long.
 */
internal sealed class SightLine
{
    private float _since;
    public float BlockedFor { get; private set; }

    /** KAR-560: what blocked the last check - for the break-off's trace. */
    public string Blocker { get; private set; }


    public bool Check(in Vector3 from, in Vector3 player, float dt)
    {
        _since += dt;
        if (_since < 0.25f) return BlockedFor <= 0f;
        _since = 0f;

        var eye = from + new Vector3(0f, 1.5f, 0f);
        var target = player + new Vector3(0f, 1.5f, 0f);
        bool blocked = false;
        string blocker = null;
        float length = Vector3.Distance(eye, target);
        I.Get<engine.physics.API>().RayCastSync(eye, target - eye, 1f, (cRef, props, t, _) =>
        {
            if (t <= 0.02f || t >= 0.98f) return;
            if (props == null
                || (props.SolidLayerMask & (CollisionProperties.Layers.StaticEnvironment | CollisionProperties.Layers.Terrain)) != 0)
            {
                blocked = true;
                blocker ??= props == null
                    ? $"a {cRef.Mobility} body without properties {t * length:F1} m along"
                    : $"'{props.Name}' ({props.SolidLayerMask}) {t * length:F1} m along";
            }
        });
        Blocker = blocked ? $"{blocker}, eye {eye} -> player {target}" : null;
        BlockedFor = blocked ? BlockedFor + 0.25f : 0f;
        return !blocked;
    }
}
