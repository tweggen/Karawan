using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using builtin.tools;
using engine.streets;
using engine.streets.generation;
using engine.world;
using engine.world.components;
using Xunit;
using Xunit.Abstractions;

namespace JoyceCode.Tests.engine.streets;


/**
 * KAR-512: what a walker stands on on the pavement, against what is drawn.
 *
 * The walking player stands on the block floor's COLLIDER (HoverSurfaceProbe.SurfaceBelow,
 * KAR-480). ExtrudePoly.BuildStaticPhys builds that collider from the bare outline: the
 * outline is split into convex pieces (Triangulate.ToConvexArrays, up to 20 corners), and each
 * piece becomes the convex hull of its corners, bottom and top. A hull's top over a point is
 * the UPPER ENVELOPE of its corners - the drawn height on a piece's outer edges, above it
 * anywhere inside. The drawn pavement is level across its width (the inset ring,
 * CapInsetEdges), which the collider never sees.
 *
 * The envelope is computed exactly here: over a convex piece, the upper hull's facet above a
 * point is one of the triangles of the piece's corners, and no triangle of its corners lies
 * above the hull, so the envelope is the highest triangle of corners over the point.
 */
public class BlockFloorColliderTests
{
    private readonly ITestOutputHelper _out;
    public BlockFloorColliderTests(ITestOutputHelper output) => _out = output;


    /** The block floor collider's top over a plan point, in the outline's own (cluster) space; null if no piece covers it. */
    internal static float? ColliderTopAt(IList<IList<Vector3>> pieces, in Vector2 p)
    {
        float? best = null;
        foreach (var piece in pieces)
        {
            int n = piece.Count;
            if (n < 3) continue;
            for (int i = 0; i < n; i++)
            for (int j = i + 1; j < n; j++)
            for (int k = j + 1; k < n; k++)
            {
                var h = DrawnBlockFloor.SurfaceAt(new() { (piece[i], piece[j], piece[k]) }, p);
                if (h is float v && (best is null || v > best)) best = v;
            }
        }
        return best is null ? null : best + MetaGen.QuarterSidewalkOffset;
    }


    private sealed record Sample(string City, float Drawn, float Collider, float Npc, bool Folded);


    /* The drawn pavement as seen from above: the highest cap triangle over the point (a fold has two). */
    private static (float? Top, int Layers) _drawnTop(List<(Vector3 a, Vector3 b, Vector3 c)> cap, in Vector2 p)
    {
        float? top = null;
        int layers = 0;
        foreach (var t in cap)
        {
            var h = DrawnBlockFloor.SurfaceAt(new() { t }, p);
            if (h is not float v) continue;
            if (top is null || Math.Abs(v - top.Value) > 1e-3f) ++layers;
            if (top is null || v > top) top = v;
        }
        return (top, layers);
    }


    /** The collider pieces as production builds them now: the drawn cap's triangles where there is a pavement ring. */
    private static IList<IList<Vector3>> _productionPieces(IList<Vector3> outline, IList<CapInsetEdge> inset)
        => ExtrudePoly.CapTrianglesOf(outline, inset, new Vector3(0f, MetaGen.QuarterSidewalkOffset, 0f));

    /** ...and as it built them before KAR-512: the bare outline's convex pieces. */
    private static IList<IList<Vector3>> _outlinePieces(IList<Vector3> outline, IList<CapInsetEdge> inset)
    {
        Triangulate.ToConvexArrays(outline, out var pieces);
        return pieces;
    }


    private static List<Sample> _measure(bool gradeSeparation, int maxCities,
        Func<IList<Vector3>, IList<CapInsetEdge>, IList<IList<Vector3>>> piecesOf = null)
    {
        var samples = new List<Sample>();
        new GenerateClustersOperator("mydear")._generateClusterList(null, out var clusters);
        foreach (var cd in clusters.Take(maxCities))
        {
            StrokeStore store = gradeSeparation
                ? StreetHarness.GenerateHeavyFirstReporting(cd.IdString, cd.Size,
                    sp => ShippedTerrain.HeightAt(cd.Pos.X + sp.Pos.X, cd.Pos.Z + sp.Pos.Y)).Item1
                : StreetHarness.Generate(cd.IdString, cd.Size);
            cd.StreetHeightSource = ShippedTerrain.StreetHeightsOf(cd, store);
            var quarters = StreetHarness.GenerateQuarters(cd, store, cd.IdString);

            foreach (var q in quarters.GetQuarters())
            {
                var outline = GenerateClusterQuartersOperator.FloorOutlineOf(q, 0f, 0f);
                if (outline.Count < 3) continue;
                var inset = GenerateClusterQuartersOperator.PavementInsetOf(q, outline);
                if (inset == null) continue;   // a flat block: no level pavement ring, no difference

                var cap = DrawnBlockFloor.CapOf(outline, inset);
                var pieces = (piecesOf ?? _outlinePieces)(outline, inset);

                foreach (var e in inset)
                {
                    // The inner edge of the pavement (by the buildings) and mid-pavement.
                    var inner = new Vector2((e.Start.X + e.End.X) / 2f, (e.Start.Z + e.End.Z) / 2f);
                    var kerb = _nearestOnOutline(outline, inner);
                    foreach (var p in new[] { inner, (inner + kerb) / 2f })
                    {
                        var (drawn, layers) = _drawnTop(cap, p);
                        var collider = ColliderTopAt(pieces, p);
                        if (drawn is null || collider is null) continue;
                        float npc = BuildingFooting.PavementHeightAt(q, p) - MetaGen.ClusterStreetHeight
                                    + 0f;   // ground terms -> the same street-surface terms as the cap
                        samples.Add(new Sample(cd.IdString, drawn.Value, collider.Value, npc, layers > 1));
                    }
                }
            }
        }
        return samples;
    }


    private static Vector2 _nearestOnOutline(IList<Vector3> outline, in Vector2 p)
    {
        Vector2 best = default;
        float bestD = float.MaxValue;
        for (int i = 0; i < outline.Count; i++)
        {
            var a = new Vector2(outline[i].X, outline[i].Z);
            var b = new Vector2(outline[(i + 1) % outline.Count].X, outline[(i + 1) % outline.Count].Z);
            var ab = b - a;
            float t = ab.LengthSquared() < 1e-9f ? 0f : Math.Clamp(Vector2.Dot(p - a, ab) / ab.LengthSquared(), 0f, 1f);
            var q = a + ab * t;
            float d = (q - p).LengthSquared();
            if (d < bestD) { bestD = d; best = q; }
        }
        return best;
    }


    private static string _stats(IEnumerable<float> values)
    {
        var v = values.OrderBy(x => x).ToList();
        if (v.Count == 0) return "n/a";
        float P(double f) => v[Math.Min(v.Count - 1, (int)(v.Count * f))];
        return $"n={v.Count} median {P(0.5):F2} p90 {P(0.9):F2} p99 {P(0.99):F2} max {v[^1]:F2}; "
               + $">0.1 m {100.0 * v.Count(x => x > 0.1f) / v.Count:F1} %, >0.3 m {100.0 * v.Count(x => x > 0.3f) / v.Count:F1} %, "
               + $">1 m {100.0 * v.Count(x => x > 1f) / v.Count:F1} %";
    }


    /**
     * The gate: on a block with a level pavement ring the collider IS the drawn cap, so the
     * walker stands where the pavement is drawn and where NPCs walk. Ten shipped terrain cities.
     */
    [Fact]
    public void TheColliderIsTheDrawnPavement()
    {
        var s = _measure(gradeSeparation: true, maxCities: 10, _productionPieces);
        Assert.True(s.Count > 10000, $"only {s.Count} pavement samples");
        _out.WriteLine($"|collider - drawn|: {_stats(s.Select(x => Math.Abs(x.Collider - x.Drawn)))}");
        foreach (var w in s.OrderByDescending(x => Math.Abs(x.Collider - x.Drawn)).Take(3))
            _out.WriteLine($"  {w.City}: drawn {w.Drawn:F2} collider {w.Collider:F2}");
        _out.WriteLine($"points where the drawn cap is folded (two layers): {s.Count(x => x.Folded)} of {s.Count}");
        float worst = s.Max(x => Math.Abs(x.Collider - x.Drawn));
        Assert.True(worst < 0.01f, $"the collider is {worst:F3} m off the drawn pavement somewhere");
    }


    /** The KAR-512 measurement of the collider built from the bare outline (before), recorded. */
    [Fact]
    [Trait("Category", "Perf")]
    public void MeasureTheColliderAgainstTheDrawnPavement()
    {
        var s = _measure(gradeSeparation: true, maxCities: 70);
        _out.WriteLine($"collider - drawn: {_stats(s.Select(x => x.Collider - x.Drawn))}");
        _out.WriteLine($"collider - drawn (below): {_stats(s.Select(x => x.Drawn - x.Collider))}");
        _out.WriteLine($"npc model - drawn: {_stats(s.Select(x => Math.Abs(x.Npc - x.Drawn)))}");
        Assert.NotEmpty(s);
    }
}
