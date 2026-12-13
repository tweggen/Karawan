using System;
using System.Collections.Generic;
using System.Numerics;

namespace engine.physics;


/**
 * KAR-572: where the player's ship appears when the player gets in.
 *
 * It used to appear exactly where the walking figure stood - at the pavement, and beside a
 * building partly inside the wall - and every contact while the physics pushed it out cost the
 * player health (measured: 1000 -> 986 for getting in on an open pavement). Getting in should cost
 * nothing, so the ship is placed first: at its hover height (the controller's own target, see
 * HoverSurfaceProbe.VehicleTargetHeight), and away from any wall within its radius.
 *
 * Pure: the caller probes the world (horizontal rays at hover height) and hands the hits in.
 */
public static class ShipPlacement
{
    /** How many horizontal probes around the ship. */
    public const int ProbeCount = 12;

    /** Clearance kept beyond the ship's radius (metres). */
    public const float Margin = 0.3f;

    /** At most this far from where the player stood (metres): a placement is a nudge, not a jump. */
    public const float MaxShift = 3f;


    /** The probe directions, horizontal, evenly spaced. */
    public static IEnumerable<Vector3> ProbeDirections()
    {
        for (int i = 0; i < ProbeCount; ++i)
        {
            float a = i * 2f * MathF.PI / ProbeCount;
            yield return new Vector3(MathF.Cos(a), 0f, MathF.Sin(a));
        }
    }


    /**
     * One step of the push-out: the horizontal shift that moves a ship of <paramref name="radius"/>
     * at the probe centre straight back from the NEAREST wall hit, by its overlap (radius + Margin
     * minus the distance). Zero when nothing is that near. Y is untouched.
     *
     * Only the nearest: one wall is hit by several neighbouring probes, and summing them would push
     * the ship several times too far. The caller re-probes from the shifted centre and repeats, so a
     * corner (two walls) is cleared in two steps; Place does that against a probe function.
     *
     * @param hits per probe: its horizontal unit direction and the distance to the first wall along
     *     it (only probes that hit something).
     */
    public static Vector3 PushStep(IEnumerable<(Vector3 Direction, float Distance)> hits, float radius)
    {
        float want = radius + Margin;
        float nearest = want;
        var shift = Vector3.Zero;
        foreach (var (dir, dist) in hits)
        {
            if (dist >= nearest) continue;
            var flat = dir with { Y = 0f };
            if (flat.LengthSquared() < 1e-8f) continue;
            nearest = MathF.Max(0f, dist);
            shift = -Vector3.Normalize(flat) * (want - nearest);
        }
        return shift;
    }


    /**
     * Where the ship goes: from <paramref name="centre"/>, up to <paramref name="steps"/> push steps
     * against <paramref name="probe"/> (the hits around a centre), never more than MaxShift from
     * where it started. Y is untouched - the caller sets the hover height.
     */
    public static Vector3 Place(Vector3 centre, float radius,
        Func<Vector3, IEnumerable<(Vector3 Direction, float Distance)>> probe, int steps = 3)
    {
        var at = centre;
        for (int i = 0; i < steps; ++i)
        {
            var step = PushStep(probe(at), radius);
            if (step.LengthSquared() < 1e-6f) break;
            at += step;
            var total = (at - centre) with { Y = 0f };
            if (total.Length() > MaxShift)
            {
                at = centre + total * (MaxShift / total.Length());
                break;
            }
        }
        return at;
    }
}
