using System.Diagnostics;
using engine.joyce;

namespace engine.behave;

/**
 * Store SpawnStatus Information per fragment.
 * Keeps a two dimensional array of SpawnStatus records
 * This class is not thread safe by definition!!
 *
 * KAR-535: the map covers the whole world. MetaGen.MaxWidth/MaxHeight are HALF extents - the world
 * runs from -MaxWidth to +MaxWidth (MetaGen.AABB) - so _si/_sk count the fragments from the centre
 * to the edge, and the arrays are 2 * _si + 1 wide, centred on _si. They used to be _si + 1 wide,
 * centred on _si / 2: the map covered only +-45 km of the +-90 km world, and the first populated
 * fragment beyond that (seen: fragment (48, 0, 114), z = 45.6 km) threw an IndexOutOfRangeException
 * on the logical thread and killed the game.
 */
public abstract class AHeatMap
{
    protected float[,] _arrayDensity;
    protected readonly int _si = (int)(world.MetaGen.MaxWidth / world.MetaGen.FragmentSize);
    protected readonly int _sk = (int)(world.MetaGen.MaxHeight / world.MetaGen.FragmentSize);


    protected abstract float _computeDensity(in Index3 idxFragment);


    /**
     * The array cell of <paramref name="idxFragment"/>; false for a fragment outside the world,
     * which has nothing in it.
     */
    protected bool _tryIndex(in Index3 idxFragment, out int i, out int k)
    {
        i = _si + idxFragment.I;
        k = _sk + idxFragment.K;
        return i >= 0 && k >= 0 && i <= 2 * _si && k <= 2 * _sk;
    }


    public float GetDensity(in Index3 idxFragment)
    {
        if (!_tryIndex(idxFragment, out int i, out int k)) return 0f;
        float density = _arrayDensity[i, k];
        if (density >= 0f)
        {
             return density;
        }

        return _computeDensity(idxFragment);
    }


    protected AHeatMap()
    {
        _arrayDensity = new float[2 * _si + 1, 2 * _sk + 1];
        /*
         * First clear the array (every cell: the loop used to stop one short of the edge). Then
         * iterate through all clusters, summing up the cluster partitions to a total of
         * 10000 == 100%.
         */
        for (int i = 0; i <= 2 * _si; ++i)
        {
            for (int k = 0; k <= 2 * _sk; ++k)
            {
                _arrayDensity[i, k] = -1f;
            }
        }
    }
}
