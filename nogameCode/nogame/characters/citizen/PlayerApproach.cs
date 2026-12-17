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


    /**
     * KAR-562: the most the walking floor may change from one step to the next (a kerb, a
     * stair). A straight-line walker that would change more is at a ledge: stepping on would
     * drop it to the ground below a block edge or a deck (CI: 3.8 m in one step), where the
     * floor probe, starting 2 m up, never finds the way back and the ledge hides the player.
     */
    public const float MaxStep = 0.5f;

    /** Would a step from a floor at <paramref name="here"/> to one at <paramref name="next"/> cross a ledge? */
    public static bool IsLedge(float here, float next) => System.MathF.Abs(next - here) > MaxStep;


    /**
     * KAR-577: how far an NPC's feet may be above the walking floor under it and still count as
     * standing on it. Measured: NPCs stand up to about 0.5 m above the probed floor (a kerb, the
     * lane's own height); one on a pedestrian lane with no collider under it stood 4.7 m (CI)
     * and 13-15 m (locally) above the street below.
     */
    public const float StandTolerance = 1f;

    /**
     * KAR-577: does an NPC whose feet are at <paramref name="feet"/> stand on nothing a walker can
     * walk on? Null if it stands on its floor, else how far above it. A straight-line walker
     * starting there would drop to the floor below on its first step - under a deck, out of sight.
     */
    public static string StandsOnNothing(in Vector3 feet, in Entity self)
    {
        float floor = FloorAt(feet, self);
        return feet.Y - floor > StandTolerance
            ? $"its feet are {feet.Y - floor:F1} m above the floor under it ({floor:F1})"
            : null;
    }


    /** How far apart WalkableStraight samples the floor. */
    public const float SampleSpacing = 0.25f;

    /**
     * KAR-562: can a straight-line walker go from <paramref name="from"/> to <paramref name="to"/>
     * (both feet positions) without crossing a ledge? Null if so, else where the ledge is.
     */
    public static string LedgeOnTheWay(in Vector3 from, in Vector3 to, in Entity self)
    {
        string nothing = StandsOnNothing(from, self);
        if (nothing != null) return nothing;
        var flat = (to - from) with { Y = 0f };
        float length = flat.Length();
        int n = System.Math.Max(1, (int)System.MathF.Ceiling(length / SampleSpacing));
        float floor = FloorAt(from, self);
        for (int i = 1; i <= n; i++)
        {
            var next = from + flat * (i / (float)n);
            next.Y = floor;
            float nextFloor = FloorAt(next, self);
            if (IsLedge(floor, nextFloor))
                return $"a ledge of {nextFloor - floor:F1} m {i * length / n:F1} m along";
            floor = nextFloor;
        }
        return null;
    }


    /**
     * What blocks the eye-height line from <paramref name="fromFeet"/> to <paramref name="toFeet"/>
     * (anything static: a building, the terrain, a ledge), or null when it is clear. One ray.
     */
    public static string SightBlocker(in Vector3 fromFeet, in Vector3 toFeet)
    {
        var eye = fromFeet + new Vector3(0f, 1.5f, 0f);
        var target = toFeet + new Vector3(0f, 1.5f, 0f);
        string blocker = null;
        float length = Vector3.Distance(eye, target);
        I.Get<engine.physics.API>().RayCastSync(eye, target - eye, 1f, (cRef, props, t, _) =>
        {
            if (t <= 0.02f || t >= 0.98f) return;
            if (props == null
                || (props.SolidLayerMask & (CollisionProperties.Layers.StaticEnvironment | CollisionProperties.Layers.Terrain)) != 0)
            {
                blocker ??= props == null
                    ? $"a {cRef.Mobility} body without properties {t * length:F1} m along"
                    : $"'{props.Name}' ({props.SolidLayerMask}) {t * length:F1} m along";
            }
        });
        return blocker == null ? null : $"{blocker}, eye {eye} -> player {target}";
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


    /** KAR-589: a new fight starts with a clear view. */
    public void Reset()
    {
        _since = 0f;
        BlockedFor = 0f;
        Blocker = null;
    }


    public bool Check(in Vector3 from, in Vector3 player, float dt)
    {
        _since += dt;
        if (_since < 0.25f) return BlockedFor <= 0f;
        _since = 0f;

        string blocker = PlayerApproach.SightBlocker(from, player);
        bool blocked = blocker != null;
        Blocker = blocker;
        BlockedFor = blocked ? BlockedFor + 0.25f : 0f;
        return !blocked;
    }
}
