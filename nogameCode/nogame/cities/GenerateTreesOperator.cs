using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using engine.joyce;
using engine.streets;
using static engine.Logger;

namespace nogame.cities;


public class GenerateTreesOperator : engine.world.IFragmentOperator 
{
    private class Context
    {
        public builtin.tools.RandomSource Rnd;
        public engine.world.Fragment Fragment;
    }
    
    private engine.world.ClusterDesc _clusterDesc;
    private string _myKey;

    public string FragmentOperatorGetPath()
    {
        return $"8001/GenerateTreesOperator/{_myKey}/{_clusterDesc.IdString}";
    }


    public void FragmentOperatorGetAABB(out engine.geom.AABB aabb)
    {
        _clusterDesc.GetAABB(out aabb);
    }


    public Func<Task> FragmentOperatorApply(engine.world.Fragment worldFragment, engine.world.FragmentVisibility visib) => new (async () =>
    {
        if (0 == (visib.How & engine.world.FragmentVisibility.Visible3dAny))
        {
            return;
        }

        var ctx = new Context()
        {
            Rnd = new(_myKey),
            Fragment = worldFragment
        };
        

        float cx = _clusterDesc.Pos.X - worldFragment.Position.X;
        float cz = _clusterDesc.Pos.Z - worldFragment.Position.Z;

        /*
         * Iterate through all quarters in the clusters and generate lots and houses.
         */
        var quarterStore = _clusterDesc.QuarterStore();

        List<InstanceDesc> listInstanceDesc = new();
        List<TreePlacement.Tree> trees = new();

        bool mergeTrees = true;

        foreach (var quarter in quarterStore.GetQuarters())
        {
            if (quarter.IsInvalid())
            {
                Trace("Skipping invalid quarter.");
                continue;
            }

            /*
             * Compute some properties of this quarter.
             * - is it convex?
             * - what is it extend?
             * - what is the largest side?
             */
            foreach (var estate in quarter.GetEstates())
            {
                /*
                 * Only consider this estate, if the center coordinate 
                 * is within this fragment.
                 */
                var center = estate.GetCenter();
                center.X += cx;
                center.Z += cz;
                if (!worldFragment.IsInsideLocal(center.X, center.Z))
                {
                    continue;
                }

                /*
                 * Ready to add a tree if there is no house.
                 */
                if (estate.GetBuildings().Count > 0)
                {
                    continue;
                }

                /*
                 * KAR-612: TreePlacement plants them, each on the drawn block floor.
                 */
                trees.Clear();
                if (TreePlacement.Plant(quarter, estate, ctx.Rnd, trees))
                {
                    quarter.Attributes |= Quarter.QuarterAttributes.Forest;
                }

                foreach (var tree in trees)
                {
                    var treePos = tree.Position with { X = tree.Position.X + cx, Z = tree.Position.Z + cz };
                    listInstanceDesc.Add(_treeInstanceGenerator.CreateInstance(
                        worldFragment, treePos, tree.Look));
                }
            }

        }
     
        // TXWTODO: Algorithmically decide between these methods to optimize performance.
        if (!mergeTrees)
        {
            /*
             * Do not merge the meshes. Enable the renderer to use instanced calls.
             */
            foreach (var instance in listInstanceDesc)
            {
                worldFragment.AddStaticInstance("nogame.cities.trees", instance);
            }
        } 
        else
        {
            MatMesh mmTrees = new();
            foreach (var instance in listInstanceDesc)
            {
                mmTrees.Add(instance);
            }
            // TXWTODO: Merge this, this is inefficient.
            var mmMerged = MatMesh.CreateMerged(mmTrees);
            var id = engine.joyce.InstanceDesc.CreateFromMatMesh(mmMerged, 1000f);
            worldFragment.AddStaticInstance("nogame.cities.trees", id);
        }

    });
    
    
    static readonly TreeInstanceGenerator _treeInstanceGenerator = new();
    
    public GenerateTreesOperator(
        engine.world.ClusterDesc clusterDesc,
        string strKey
    ) {
        _clusterDesc = clusterDesc;
        _myKey = strKey;
    }
    
    
    public static engine.world.IFragmentOperator InstantiateFragmentOperator(IDictionary<string, object> p)
    {
        return new GenerateTreesOperator(
            (engine.world.ClusterDesc)p["clusterDesc"],
            (string)p["strKey"]);
    }
}
