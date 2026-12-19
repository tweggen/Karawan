using System.Collections.Generic;
using System.Numerics;
using engine.streets;

namespace nogame.cities;


/**
 * Where GenerateTreesOperator plants the trees of one estate, and how high: pure, so xUnit
 * links it and measures it on the shipped world.
 *
 * KAR-612: each tree stands on the drawn block floor at its own position
 * (BuildingFooting.FloorHeightAt). It used to take one height per estate - the block's
 * fitted pad (Quarter.GroundHeightAt) at the estate's centre, plus 2.15 - for every tree
 * scattered over it: the pad is not the drawn floor, and the estate slopes, so trees floated
 * on one side and sank on the other.
 *
 * The random draws are the operator's, in its order: one to skip the estate, then per try
 * two for the position and per planted tree one for its look - the layout is the one that
 * shipped, only the heights change.
 */
public static class TreePlacement
{
    /** Share of empty estates that get no trees (a draw at or below it skips the estate). */
    public const float SkipShare = 0.7f;
    /** The estate area one tree takes, m². */
    public const float AreaPerTree = 1.6f;
    public const int MaxTreesPerEstate = 80;


    public readonly record struct Tree(Vector3 Position, int Look);


    /**
     * The trees of one estate with no building, in CLUSTER coordinates (X, Z) and world height
     * (Y), appended to <paramref name="into"/>. True when it planted a forest (the random layout).
     */
    public static bool Plant(Quarter quarter, Estate estate, builtin.tools.RandomSource rnd, List<Tree> into)
    {
        if (rnd.GetFloat() <= SkipShare) return false;
        if (0 == estate.GetIntPoly().Count) return false;

        float area = estate.GetArea();
        if (area < AreaPerTree)
        {
            /*
             * Less than one tree's area: a single tree in the middle.
             */
            var centre = estate.GetCenter();
            into.Add(new Tree(_onFloor(quarter, centre.X, centre.Z), rnd.Get16()));
            return false;
        }

        if (area < 2f * AreaPerTree) return false;

        int nTrees = (int)((area + 1f) / AreaPerTree);
        if (nTrees > MaxTreesPerEstate) nTrees = MaxTreesPerEstate;
        int nPlanted = 0, iterations = 0;
        var extent = estate.GetMaxExtent();
        var min = estate.getMin();
        while (nPlanted < nTrees && iterations < 4 * nTrees)
        {
            iterations++;
            var p = new Vector3(
                min.X + rnd.GetFloat() * extent.X,
                0f,
                min.Z + rnd.GetFloat() * extent.Z);
            if (!estate.IsInside(p)) continue;
            into.Add(new Tree(_onFloor(quarter, p.X, p.Z), rnd.Get16()));
            nPlanted++;
        }

        return nPlanted > 0;
    }


    private static Vector3 _onFloor(Quarter quarter, float x, float z)
        => new(x, engine.streets.generation.BuildingFooting.FloorHeightAt(quarter, new Vector2(x, z)), z);
}
