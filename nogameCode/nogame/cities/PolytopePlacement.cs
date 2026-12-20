using System.Numerics;
using engine.streets;

namespace nogame.cities;


/**
 * How high GeneratePolytopeOperator stands a polytope (the rest point's stand and ball):
 * pure, so xUnit links it and measures it on the shipped world.
 *
 * KAR-614: the stand stands on the drawn block floor at the estate's centre
 * (BuildingFooting.FloorHeightAt), lifted by StandLift. It used to take the block's fitted
 * pad (Quarter.GroundHeightAt) + 2.5 - the error KAR-612 fixed for the trees: the pad is
 * not the drawn floor, so the stand floated or sank by the difference. StandLift keeps
 * the lift the stand always had over the pavement (2.5 over the pad, which is the
 * pavement's 2.15 plus 0.35).
 */
public static class PolytopePlacement
{
    /** How far the stand stands above the drawn floor, m. */
    public const float StandLift = 0.35f;


    /**
     * World height of the stand at an estate centre in CLUSTER coordinates (X, Z); null
     * when the estate has no block, and the caller keeps its own fallback.
     */
    public static float? StandHeightOf(Quarter quarter, in Vector3 v3EstateCenter)
    {
        if (null == quarter) return null;
        return engine.streets.generation.BuildingFooting.FloorHeightAt(
                   quarter, new Vector2(v3EstateCenter.X, v3EstateCenter.Z))
               + StandLift;
    }
}
