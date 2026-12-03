namespace engine.streets.generation;


/**
 * How deep a road's collider reaches below the road (KAR-524).
 *
 * A ground street's carriageway and junction cap used to be slabs 0.1 m thick with nothing
 * under them - the terrain has no collider. The player's ship has a zero-height body
 * (HoverModule) and descends at up to 16 m/s, 0.27 m per 1/60 s step: dropping from the terrain
 * into a cutting it passed through the slab, and from below its probe saw the slab's top and
 * pushed it against the underside (owner report 2026-12-03, Yelukhdidru). Beside an embankment
 * it could also pass under a road standing higher than the terrain.
 *
 * So a GROUND street or junction gets a skirt of Depth. Ramps, bridges and tunnels keep a thin
 * slab: they are driven under.
 *
 * Depth is bounded on both sides, measured over the 70 shipped cities
 * (StreetSkirtClearanceTests):
 * - below by the ship's motion per step (0.27 m at the descent limit), with a wide margin;
 * - above by what passes under a ground street: a tunnel's road comes no closer than 2.89 m,
 *   and a ship in it hovers SurfaceClearance (1 m) above that road, so the skirt must end more
 *   than 1 m above the tunnel road: 2.89 - 1 - 0.5 margin = 1.39 m. A ramp under a street is
 *   at most centimetres below it (its foot), where the ship is above the street anyway.
 */
public static class StreetSkirt
{
    /** How deep a ground street's or ground junction's collider reaches below its road, in metres. */
    public const float Depth = 1.0f;

    /** The slab under a ramp, bridge or tunnel - driven under, so kept thin. */
    public const float StructureThickness = 0.1f;


    public static float ThicknessFor(in Stroke stroke)
        => !StrokeKinds.IsStructure(stroke.Kind) && stroke.Level == 0 && stroke.A.Level == 0 && stroke.B.Level == 0
            ? Depth : StructureThickness;


    public static float ThicknessFor(in StreetPoint junction)
        => junction.Level == 0 ? Depth : StructureThickness;
}
