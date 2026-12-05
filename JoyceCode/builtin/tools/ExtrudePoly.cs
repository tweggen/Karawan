using static engine.Logger;
using BepuPhysics.Collidables;
using BepuUtilities.Collections;
using BepuPhysics;
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using System.ComponentModel.DataAnnotations;
using engine;
using engine.geom;

namespace builtin.tools
{
    public class ExtrudePoly
    {
        private static readonly engine.Dc _dc = engine.Dc.Tools;

        private readonly List<Vector3> _poly;
        private readonly List<Vector3> _path;
        private readonly int _physIndex;
        private readonly float _mpt;
        private readonly bool _inverseTexture;
        private readonly bool _addFloor;
        private readonly bool _addCeiling;
        public bool PairedNormals { get; set; } = false;
        public bool TileToTexture { get; set; } = false;

        /**
         * An inset for the ceiling cap, one entry per polygon EDGE, or null for a cap that
         * is a plain fan over the polygon.
         *
         * With this set the cap comes out as one quad along each edge, between the edge and
         * its two inset points, plus the interior left over - which is tessellated exactly
         * as the whole cap used to be. That matters when the polygon is NOT planar - a city
         * block outline whose corners each sit at their own road's height, say - because
         * the fan across such a ring warps, and where it warps is decided by the
         * tessellator's sweep rather than by anything geometric.
         *
         * A rim quad has no cross-gradient exactly when each of its vertices carries the
         * height the edge has at that vertex's own projection onto it, which is why the
         * inset belongs to the edge and not to the corners at its ends: a point shared by
         * two edges would have to carry two heights at once. See builtin.tools.CapInsetEdge.
         *
         * Positions are in the polygon's own space, i.e. before the extrusion path is added;
         * they are raised by the same path the cap is. The count must match the polygon's or
         * the inset is ignored. Applies to the ceiling only - the floor cap, which faces the
         * other way, is emitted as before.
         */
        public IList<CapInsetEdge> CapInsetEdges { get; set; } = null;

        public bool SkipSmall { get; set; } = true;

        public bool TraceArea { get; set; } = false;

        private engine.physics.API _aPhysics;
    
        public void BuildGeom(
            in engine.joyce.Mesh g)
        {

            if (PairedNormals)
            {
                if (null == g.Normals)
                {
                    g.Normals = new List<Vector3>();
                }
            }
            var vh = _path[0];
            
            /*
             * Unfortunately, we cannot directly build the poly, we need to take care
             * no wall has a length longer than texture length (_mpt)
             */
            List<Vector3> p = new();
            List<float> listU = new();
            if (TileToTexture) {
                int n = _poly.Count;
                
                float uCurr = 0f;

                for (int i = 0; i < n; ++i)
                {
                    /*
                     * First, add the current point and the u value we currently are using.
                     */
                    Vector3 v3Curr = _poly[i];
                    p.Add(v3Curr);
                    listU.Add(uCurr);

                    /*
                     * The next one (or the first) obviously is the target.
                     */
                    var v3Target = _poly[(i+1)%n];

                    /*
                     * Now add inbetween points of the wall is longer than the texture.
                     */
                    while (true)
                    {
                        Vector3 v3Delta = v3Target - v3Curr;
                        float lDelta = v3Delta.Length();

                        /*
                         * Where would the end of the texture be?
                         */
                        float uDelta = lDelta / _mpt;
                        float uThen = uCurr + uDelta;

                        /*
                         * Figure out, if we want to use the poly as is
                         * or want to stretch the texture a little bit
                         * to avoid miniature stitches.
                         */
                        if (uThen > 1.1f)
                        {
                            /*
                             * OK, the extent we are facing would be too long.
                             * So add an additional set of points
                             */
                            v3Curr = v3Curr + (v3Target - v3Curr) * 1f / uDelta;
                            uCurr = 1f;

                            p.Add(v3Curr);
                            listU.Add(uCurr);

                            uCurr = 0f;
                            if (PairedNormals)
                            {
                                p.Add(v3Curr);
                                listU.Add(uCurr);
                            }
                        }
                        else
                        {
                            /*
                             * This still might be a tiny bit too long, however, we just stretch
                             * the texture a bit. This avoids small irritating stripes of color.
                             */
                            if (uThen >= 1f)
                            {
                                uThen = 1f;
                                uCurr = 0f;
                            }
                            
                            /*
                             * This is not too long, so we can finally add the target point if required.
                             */
                            if (PairedNormals)
                            {
                                v3Curr = v3Target;
                                listU.Add(uThen);
                                p.Add(v3Curr);
                                
                            }
                            
                            /*
                             * We now can leave the while look, there is no more point to emit.
                             */
                            break;
                        }
                    }
                }
            }
            else
            {
                if (PairedNormals)
                {
                    for (int i = 0; i < p.Count; ++i)
                    {
                        p.Add(_poly[i]);
                        listU.Add(0f);
                        p.Add(_poly[i]);
                        listU.Add(0f);
                    }
                }
                else
                {
                    p = _poly;
                    for (int i = 0; i < p.Count; ++i)
                    {
                        listU.Add(0f);
                    }
                }
            }

            float it;
            float ot;
            if( _inverseTexture )
            {
                it = -1f;
                ot = 1f;
            } else
            {
                it = 1f;
                ot = 0f;
            }

            var q = _inverseTexture;

            /*
             * We need the length of the path vector ("h") to correctly assign the
             * textures.
             */
            var h = vh.Length();

            /*
             * Plus we need the unit vector to properly move along the path.
             */
            var vu = Vector3.Normalize(vh);

            /*
            * We need to compute the number of mesh "rows" to compose the building from.
            * 
            * We need to do one mesh row every _mpt plus one
            * last row of the remaining meters.
            * 
            * That means: we generate one bottom vertice ring, nCompleteRows vertice rings
            * inbetween and one top Ring.
            */
            uint nCompleteRows = (uint)( h / _mpt );

            /* 
             * (Note, if lastRowHeight is less than 1cm and nCompleteRows>=1 , we do one complete
             * row less and do a proper last row with that cm included.)
             */
            float lastRowHeight = h - nCompleteRows * _mpt;

            if (lastRowHeight < 0f)
            {
                ErrorThrow("lastRowHeight is < 0.", le => new InvalidOperationException( le ));
            }

            /* 
             * (Note, if lastRowHeight is less than 1cm and nCompleteRows>=1 , we do one complete
             * row less and do a proper last row with that cm included.)
             */
            if (nCompleteRows >= 1)
            {
                if (lastRowHeight <= 0.01f)
                {
                    --nCompleteRows;
                    lastRowHeight += _mpt;
                }
            }

            var du = _mpt;
            var dv = _mpt;

            /*
             * Standard row height.
             */
            var vrh = vu;
            vrh *= _mpt;

            /*
             * Last row height.
             */
            var lrh = vu;
            lrh *= lastRowHeight;

            uint i0 = g.GetNextVertexIndex();

            /*
             * Define vertices of the house.
             * 
             * Vertices are:
             * 0 1 1 2 ..<nCompleteRows> <nCompleteRows+1> First Column
             * 
             * <nCompleteRows>..<1*(nCompleteRows+2>+nCompleteRows+1>)
             * ... etc
             * for p.length+1 columns.
             */
            int polyLen = p.Count;
            
            /*
             * When we are in paired normals mode, we already have a point that
             * is closing to the opening one.
             *
             * However, when we just are connecting, we do not.
             */
            int loopLen = polyLen + (PairedNormals ? 0 : 1);
            for (int j=0; j<loopLen; j++ )
            {
                int i = j % polyLen;
                Vector3 vc = p[i];

                Vector3 vnPairNormal = default;
                if (PairedNormals)
                {
                    /*
                     * The pair normal is the cross product between the difference between
                     * this point of pairs and the up vector.
                     */
                    Vector3 vuTangent = p[((j%polyLen) & (~1)) + 1] - p[((j%polyLen) & (~1)) + 0];
                    vuTangent /= vuTangent.Length();
                    // This is minus cross product because gl operates counterclockwise
                    vnPairNormal = -Vector3.Cross(vu, vuTangent);
                }

                /*
                 * Bottom ring
                 */
                g.p(vc); g.UV(ot+it*listU[i], ot+it*1f);
                if (PairedNormals) g.N(vnPairNormal);

                
                /*
                 * Complete rings
                 */

                /*
                * This is the current position along the path.
                */
                for (int row=0; row<nCompleteRows; row++)
                {
                    vc += vrh;

                    /*
                     * First, the "top" vertex of the previous layer, then the "bottom" vertex 
                     * of the next layer.
                     * 
                     * TXWTODO: Replace 0.;1. with the corresponding segment of the texture.
                     */
                    g.p(vc); g.UV(ot+it*listU[i], ot+it*0f);
                    if (PairedNormals) g.N(vnPairNormal);
                    g.p(vc); g.UV(ot+it*listU[i], ot+it*1f);
                    if (PairedNormals) g.N(vnPairNormal);
                }

                /*
                 * Ceiling.
                 */
                vc += lrh;
                g.p(vc); g.UV(ot+it*listU[i], ot+it*(1f-lastRowHeight/_mpt));
                if (PairedNormals) g.N(vnPairNormal);
            }

            /*
             * How many vertices are in one column?
             */
            uint columnHeight = (nCompleteRows + 1) * 2;

            /*
             * If we are working in paired normals mode, we create the columns per pair of vertices.
             */
            uint sideIncrement = PairedNormals ? 2u : 1u;
            for (uint side=0; side<polyLen; side+=sideIncrement)
            {
                /*
                 * We need to generate 2 triangles for every complete row
                 * plus one for the extra row.
                 */
                uint i = side * columnHeight + i0;
                var rows = nCompleteRows + 1;
                uint nx = columnHeight;  // Offset to the next vertex in the ring on the same level
                uint ny = 1; // Offset to the vertex in the same column on the next higher level.
                for (uint row=0; row<rows; ++row )
                {
                    g.Idx(i + 0, i + nx, i + ny);
                    g.Idx(i + ny, i + nx, i + nx + ny);
                    /*
                     * Advance to the next row. One row consists of two vertices.
                     */
                    i += 2;
                }
            }

            /*
             * Do we want to have a ceiling?
             * TXWTODO: Different material?
             * 
             * We add the points again to have plain uv values.
             */
            if (_addCeiling)
            {
                /*
                 * First, push the vertices.
                 * Then we create triangulation indices and add them.
                 */
                List<Vector3> topPlane = new();
                foreach(var op in p)
                {
                    Vector3 tp = op + vh;
                    topPlane.Add(tp);
                }
                // Why? IDK, was wrong.
                // topPlane.Reverse();

                List<CapInsetEdge> raised = null;
                if (null != CapInsetEdges)
                {
                    raised = new List<CapInsetEdge>(CapInsetEdges.Count);
                    foreach (var e in CapInsetEdges)
                    {
                        raised.Add(new CapInsetEdge(e.Start + vh, e.End + vh));
                    }
                }

                BuildCap(g, topPlane, raised, vu, PairedNormals);
            }

            if (_addFloor)
            {
                /*
                 * First, push the vertices.
                 * Then we create triangulation indices and add them.
                 */
                List<Vector3> bottomPlane = new();
                foreach(var op in p)
                {
                    Vector3 tp = op;
                    bottomPlane.Add(tp);
                }
                // bottom plane is viewed from, well the bottom, so it has the opposite order.
                bottomPlane.Reverse();
                /*
                 * We hard code the UV to be a bit next to zero to make up for any range problems
                 *
                 * Same plane as the ceiling; the "clockwise" argument is what turns the face
                 * round to look the other way.
                 */
                builtin.tools.Triangulate.ToMesh(
                    bottomPlane, vu, PairedNormals?vu:Vector3.Zero, Vector2.One/64f, g, true);
            }
        }


        /**
         * The whole ceiling cap of an extrusion, into the mesh.
         *
         * With an inset the cap is a rim of quads and corner wedges plus the interior;
         * without one it is the fan it has always been. The interior is tessellated
         * through exactly the same call the whole cap used to go through, so it is the
         * surface it was, only smaller.
         *
         * ⚠️ STATIC, AND CALLED FROM OUTSIDE BuildGeom ON PURPOSE. A building's floor is
         * founded on the block floor's cap (streets.generation.BlockFloor), so something
         * other than the renderer has to be able to ask what that cap IS. A second
         * derivation of "the rim is a quad per edge and the interior is what is left" is
         * a surface that agrees with the drawn one until one of the two is edited, which
         * is the whole shape of §7r and §7s; there is one expression instead.
         *
         * The polygon and the inset arrive already raised by the extrusion path.
         *
         * We hard code the UV to be a bit next to zero to make up for any range problems.
         * The cap is perpendicular to the extrusion, so vuPlane IS its plane and the
         * tessellator is told so rather than left to derive one from the polygon. That
         * derivation is what used to decide which way the cap faced, and for a polygon
         * that is not planar - a city block traced over a hillside - it flipped: see
         * Triangulate.ToMesh. Whether per vertex normals are wanted is a separate
         * question and stays with PairedNormals.
         */
        /**
         * KAR-512: the floor's collider pieces when it has a level pavement ring - the DRAWN cap's
         * own triangles, at the bottom of the extrusion (each becomes a prism up to the cap).
         *
         * Built from the bare outline, the collider was the convex hull of up to twenty corners
         * per piece: its top is the UPPER ENVELOPE of those corners, equal to the drawn floor on
         * the piece's edges and above it inside, and it never saw the level pavement ring at all.
         * Measured over the seventy shipped cities at 361 462 pavement points: above the drawn
         * pavement by more than 0.1 m at 42 %, 0.3 m at 17 %, 1 m at 4.2 %, by up to 12 m; and
         * below it by more than 0.1 m at 23 % - the walking player floated toward the buildings'
         * floor while NPCs walked on the drawn pavement. Asking BuildCap - the call the drawn
         * floor comes from - makes the collider and the picture one expression.
         */
        public static List<IList<Vector3>> CapTrianglesOf(IList<Vector3> outline, IList<CapInsetEdge> inset,
            in Vector3 vh)
        {
            var mesh = new engine.joyce.Mesh("capphys");
            BuildCap(mesh, new List<Vector3>(outline), inset == null ? null : new List<CapInsetEdge>(inset),
                Vector3.Normalize(vh), false);
            var tris = new List<IList<Vector3>>(mesh.Indices.Count / 3);
            for (int i = 0; i + 2 < mesh.Indices.Count; i += 3)
            {
                var a = mesh.Vertices[(int)mesh.Indices[i]];
                var b = mesh.Vertices[(int)mesh.Indices[i + 1]];
                var c = mesh.Vertices[(int)mesh.Indices[i + 2]];
                // No area in plan: its prism would be flat, and a flat hull is not a shape.
                float planArea2 = (b.X - a.X) * (c.Z - a.Z) - (c.X - a.X) * (b.Z - a.Z);
                if (Single.Abs(planArea2) < 1e-4f) continue;
                tris.Add(new List<Vector3> { a, b, c });
            }
            return tris;
        }


        public static void BuildCap(
            in engine.joyce.Mesh g,
            in List<Vector3> outer,
            in List<CapInsetEdge> inset,
            in Vector3 vuPlane,
            bool pairedNormals)
        {
            List<Vector3> topInset = null;
            if (null != inset && inset.Count == outer.Count && outer.Count >= 3)
            {
                topInset = _buildCapRim(g, outer, inset, vuPlane, pairedNormals);
            }

            builtin.tools.Triangulate.ToMesh(
                topInset ?? outer, vuPlane, pairedNormals ? vuPlane : Vector3.Zero,
                Vector2.One / 64f, g);
        }


        /**
         * The rim of the cap: one quad along every edge of the polygon. Returns the
         * interior ring left over, for the caller to tessellate.
         *
         * A rim quad is (outer i, outer i+1, end of inset i, start of inset i). Both of its
         * inner vertices belong to that one edge and carry the height the edge has directly
         * across from them, so all four heights lie on the plane h = h0 + s*x and the quad
         * is level across EXACTLY - at any corner angle, with no vertex shared between two
         * edges and so no compromise to make. Neighbouring quads meet only at the outer
         * corner, where both agree on the corner's own height trivially.
         *
         * The winding is derived from the ring's own signed area about the cap plane rather
         * than assumed from the order the caller passes its polygon in. That is the same
         * property Triangulate.ToMesh has - it emits counterclockwise about the plane it is
         * given whichever way the contour runs - and it is worth having for the same reason:
         * GlThreeD culls back faces, so a rim wound the other way round is not a shading
         * artefact, it is a missing pavement with a complete mesh and nothing in the log.
         * Half a hillside city's block floors went missing that way once already.
         *
         * The centroid is subtracted before the cross products because a cluster coordinate
         * is up to a couple of thousand metres from its origin while the quantity being
         * summed is an area of a few hundred square metres; the terms cancel exactly in
         * exact arithmetic and only approximately in single precision.
         */
        private static List<Vector3> _buildCapRim(
            in engine.joyce.Mesh g,
            in List<Vector3> outer,
            in List<CapInsetEdge> inset,
            in Vector3 vuPlane,
            bool pairedNormals)
        {
            int n = outer.Count;

            Vector3 centroid = Vector3.Zero;
            foreach (var v in outer) centroid += v;
            centroid /= n;

            Vector3 v3Area = Vector3.Zero;
            for (int i = 0; i < n; ++i)
            {
                v3Area += Vector3.Cross(outer[i] - centroid, outer[(i + 1) % n] - centroid);
            }

            bool isCcw = Vector3.Dot(v3Area, vuPlane) > 0f;

            for (int i = 0; i < n; ++i)
            {
                uint i0 = g.GetNextVertexIndex();

                foreach (var v in new[]
                         {
                             outer[i], outer[(i + 1) % n], inset[i].End, inset[i].Start
                         })
                {
                    g.p(v);
                    g.UV(Vector2.One / 64f);
                    if (pairedNormals) g.N(vuPlane);
                }

                if (isCcw)
                {
                    g.Idx(i0 + 0, i0 + 1, i0 + 2);
                    g.Idx(i0 + 0, i0 + 2, i0 + 3);
                }
                else
                {
                    g.Idx(i0 + 0, i0 + 2, i0 + 1);
                    g.Idx(i0 + 0, i0 + 3, i0 + 2);
                }
            }

            /*
             * The interior reaches back out to the polygon at every corner - that is the
             * ramp where the rim pinches - and the two agree there, since both take the
             * corner's own height.
             */
            var ring = new List<Vector3>(3 * n);
            for (int i = 0; i < n; ++i)
            {
                ring.Add(outer[i]);
                ring.Add(inset[i].Start);
                ring.Add(inset[i].End);
            }

            return ring;
        }


        private static void _emptyFree()
        {
        }

        private static Action _emptyCreate(IList<StaticHandle> staticHandles)
        {
            return () => { };
        }

        /**
         * Return a StaticDescription and a dtor for the shapes used within.
         */
        public Func<IList<StaticHandle>, Action> BuildStaticPhys(
            engine.world.Fragment worldFragment,
            engine.physics.CollisionProperties? collisionProperties = null)
        {
            var vh = _path[0];
            List<Vector3> listBreak = new()
            {
//                new Vector3(1923f, 91f, -5544f),
//                new Vector3(2201.7405f, 126.32393f, -6394.8325f),
//                new Vector3(1899.43f,63.84f,-5479.374f)
            };


            float vhLength2 = vh.LengthSquared();
            if (SkipSmall && vhLength2 < 0.015f)
            {
                if (TraceArea) Warning(_dc, $"Very small polygon.");
                return _emptyCreate;
            }
            
            if (null == _poly)
            {
                ErrorThrow( "Got a null polygon.", le => new ArgumentNullException(le) );
            }

            /*
             * Resolved here rather than in the constructor. Only the physics half needs
             * it, and asking for it up front is what made BuildGeom - the geometry this
             * class exists for - unreachable from a test with no engine behind it.
             */
            _aPhysics ??= I.Get<engine.physics.API>();


            Func<IList<StaticHandle>, Action> fCreatePhys = new((IList<StaticHandle> staticHandles) =>
            {
                lock (worldFragment.Engine.Simulation)
                {
                    var bufferPool = _aPhysics.BufferPool;
                    var simulation = _aPhysics.Simulation;

                    List<float> listAreas = new();
                    List<ConvexHull> convexHullsToRelease = new();

                    IList<IList<Vector3>> listConvexPolys;
                    bool fromCap = _addCeiling && null != CapInsetEdges;
                    if (fromCap)
                    {
                        listConvexPolys = CapTrianglesOf(_poly, CapInsetEdges, vh);
                    }
                    else
                    {
                        builtin.tools.Triangulate.ToConvexArrays(_poly, out listConvexPolys);
                    }
                    BepuPhysics.Collidables.CompoundBuilder builder = new BepuPhysics.Collidables.CompoundBuilder(
                        bufferPool, worldFragment.Engine.Simulation.Shapes, 8);
                    var identityPose = new BepuPhysics.RigidPose
                        { Position = new Vector3(0f, 0f, 0f), Orientation = Quaternion.Identity };

                    /*
                    * for each of the convex polys, build a convex hull from it.
                    */
                    int nConvex = 0;
                    int nDegenerate = 0;
                    foreach (var convexPoly in listConvexPolys)
                    {
                        int nPoints = 2 * convexPoly.Count;
                        if (nPoints <= 4)
                        {
                            if (TraceArea) Error(_dc, $"Invalid number of points in complex polygon.");
                            /*
                           * Do not add this as a complex hull.
                           */
                            continue;
                        }

                        /*
                         * The cap's own triangles are what the floor IS; a small one at a
                         * corner is still pavement, and skipping it would drop the walker
                         * through to the terrain there.
                         */
                        if (SkipSmall && !fromCap)
                        {
                            Vector3 p0 = convexPoly[0];

                            foreach (var v3Break in listBreak)
                            {
                                int f = 0;
                                foreach (var p in convexPoly)
                                {
                                    if (p.X > v3Break.X)
                                    {
                                        f |= 1;
                                    }
                                    else
                                    {
                                        f |= 2;
                                    }

                                    if (p.Z > v3Break.Z)
                                    {
                                        f |= 4;
                                    }
                                    else
                                    {
                                        f |= 8;
                                    }
                                }
                            }
                            
                            int l = convexPoly.Count;
                            float area = 0f;
                            for (int i = 1; i < l - 1; ++i)
                            {
                                var localArea = Vector3.Cross(convexPoly[i] - p0, convexPoly[i + 1] - p0).Length() / 2f;
                                if (TraceArea) Trace(_dc, $"localArea = {localArea}");
                                area += localArea;
                            }
                            listAreas.Add(area);

                            if (area < 10f)
                            {
                                if (TraceArea) Warning(_dc, $"Suspiciosly small area {area}");
                                continue;
                            }
                        }
                        
                        QuickList<Vector3> pointsConvexHull = new QuickList<Vector3>(nPoints, bufferPool);
                        AABB aabbVolumeTest = new();
                        foreach (var p3 in convexPoly)
                        {
                            var pBottom = worldFragment.Position + p3;
                            var pTop = worldFragment.Position + p3 + vh;
                            /*
                            * Just add the bottom because we do not want to consider the height. 
                            */
                            if (SkipSmall) aabbVolumeTest.Add(pBottom);
                            pointsConvexHull.AllocateUnsafely() = pBottom;
                            pointsConvexHull.AllocateUnsafely() = pTop;
                        }

                        if (SkipSmall && !fromCap && aabbVolumeTest.Radius < 0.1f)
                        {
                            if (TraceArea) Warning(_dc, $"Warning: Suspiciously small convex hull.");
                            /*
                            * Do not add this as a complex hull. 
                            */
                            pointsConvexHull.Dispose(bufferPool);   // KAR-532: taken from the pool, never returned
                            continue;
                        }

                        var pointsBuffer = pointsConvexHull.Span.Slice(pointsConvexHull.Count);
                        bool added = TryAddHull(pointsBuffer, bufferPool, ref builder, convexHullsToRelease);
                        pointsConvexHull.Dispose(bufferPool);
                        if (!added)
                        {
                            ++nDegenerate;
                            continue;
                        }

                        nConvex++;
                    }

                    if (nDegenerate > 0)
                    {
                        Trace(_dc, $"ExtrudePoly: skipped {nDegenerate} hull(s) without volume.");
                    }

                    if (nConvex > 0)
                    {
                        builder.BuildKinematicCompound(out var compoundChildren, out var vCompoundCenter);
                        builder.Reset();
                        var pshapeCompound = new Compound(compoundChildren);
                        var shapeIndex = simulation.Shapes.Add(pshapeCompound);
                        var staticDescription = new StaticDescription(vCompoundCenter, shapeIndex);
                        
                        var staticHandle = simulation.Statics.Add(staticDescription);
                        staticHandles.Add(staticHandle);
                        if (null != collisionProperties)
                        {
                            _aPhysics.AddCollisionEntry(staticHandle, collisionProperties);
                        }

                        if (TraceArea) Trace(_dc, $"vCompoundCenter = {vCompoundCenter} staticHandle = {staticHandle}");

                        foreach (var v3Break in listBreak)
                        {
                            if ((vCompoundCenter - v3Break).Length() < 5f)
                            {
                                /* break here for the exact center.
                              */
                                int a = 1;
                            }
                        }

                        // Return release shapes function.
                        return new Action(() =>
                        {
                            lock (worldFragment.Engine.Simulation)
                            {
                                /*
                                 * First, release the compound structure.
                                 */
                                pshapeCompound.Dispose(bufferPool);

                                /*
                                 * After that, release the convex shapes contained within.
                                 */
                                foreach (var convexHull in convexHullsToRelease)
                                {
                                    convexHull.Dispose(bufferPool);
                                }

                                _aPhysics.RemoveCollisionEntry(staticHandle);
                            }
                        });
                    }
                    else
                    {
                        return _emptyFree;
                    }
                }
            });

            return fCreatePhys;
        }


        /**
         * KAR-532: the convex hull over <paramref name="points"/> as a kinematic child of
         * <paramref name="builder"/>, or false - and nothing added - when it has no volume.
         * ConvexHullHelper.CreateShape says so by returning false (it has already released the
         * hull then); adding it anyway put a hull into the compound that ray tests cannot handle,
         * and Bepu's debug assertion killed the game the first time the walker's ground probe hit
         * it.
         */
        public static bool TryAddHull(Span<Vector3> points, BepuUtilities.Memory.BufferPool bufferPool,
            ref BepuPhysics.Collidables.CompoundBuilder builder, List<ConvexHull> hullsToRelease)
        {
            // KAR-534: centred first - at world coordinates thin slabs broke the hull computation.
            if (!engine.physics.HullShapes.Create(points, bufferPool, out var vCenter, out var hull))
            {
                return false;
            }
            hullsToRelease.Add(hull);

            /*
             * Assuming, we are adding a static, we add the shape assuming infinite mass.
             */
            var shapeIndex = builder.Shapes.Add(hull);
            builder.AddForKinematic(shapeIndex,
                new BepuPhysics.RigidPose { Position = vCenter, Orientation = Quaternion.Identity }, 1f);
            return true;
        }


        /**
         * @param poly
         *     The polygon to be used for extrusion. The polygon needs to be counterclockwise.
         */
        public ExtrudePoly(
            IList<Vector3> poly,
            IList<Vector3> path,
            int physIndex,
            float metersPerTexture,
            bool inverseTexture,
            bool addFloor,
            bool addCeiling
        ) {
            if (null==poly) 
            {
                ErrorThrow("Got a null polygon.", le => new ArgumentNullException(le));
            }

            if (poly.Count < 3)
            {
                ErrorThrow("Polygon needs to have at least 3 points.", le => new ArgumentException(le));
            }
            
            if (null==path)
            {
                ErrorThrow("Got a null path", le => new ArgumentNullException(le));
            }
            _poly = new List<Vector3>( poly );
            _path = new List<Vector3>( path );
            _physIndex = physIndex;
            _mpt = metersPerTexture;
            _inverseTexture = inverseTexture;
            _addFloor = addFloor;
            _addCeiling = addCeiling;
        }
    }
}
