using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;

namespace engine.tale;


/// <summary>The kinds of opportunity S5 knows (docs/tale/plans/proposed/TALE-S5-SURFACING.md §3.1).</summary>
public enum OpportunityKind
{
    /// <summary>An NPC would ask the player (S3): its offer.</summary>
    Request,
    /// <summary>An NPC would walk up to the player: the racket's offer today, a request from S5-c.</summary>
    Approach,
    /// <summary>An NPC pressing another NPC or group, where the player could step in (a <see cref="PressureRecord"/>).</summary>
    Situation,
    /// <summary>Trouble of someone the player knows (S5-d, a <see cref="Hook"/>), when its subject is within reach.</summary>
    Hook
}


/// <summary>
/// One thing the player could act on now, with its source in TALE state: there is no opportunity
/// without one. <paramref name="NpcId"/> is the NPC it is about (for a situation the one nearer the
/// centre, <paramref name="OtherNpcId"/> the other side); <paramref name="Source"/> says why, for the
/// debug views and the logs. <paramref name="Type"/> is the request type of a request, the storylet of
/// a situation. <see cref="Id"/> names the opportunity across scans (S5-b's budget keeps it by that).
/// </summary>
public sealed record Opportunity(OpportunityKind Kind, int NpcId, float Distance, string Source,
    string Type = null, int OtherNpcId = -1)
{
    /// <summary>Stable across scans: the kind and its NPC; a situation by both sides and its storylet.</summary>
    public string Id => Kind switch
    {
        OpportunityKind.Situation => $"situation:{System.Math.Min(NpcId, OtherNpcId)}:{System.Math.Max(NpcId, OtherNpcId)}:{Type}",
        OpportunityKind.Hook => $"hook:{NpcId}:{Type}",
        _ => $"{Kind.ToString().ToLowerInvariant()}:{NpcId}"
    };
}


/// <summary>An NPC the scan may consider, where it is (seen, or where its schedule puts it).</summary>
public readonly record struct OpportunityNpc(int NpcId, Vector3 Position);


/// <summary>What one scan found around <paramref name="Centre"/>, nearest first.</summary>
public sealed record OpportunityReading(Vector3 Centre, float Radius, int NpcsNear, IReadOnlyList<Opportunity> Items)
{
    public static readonly OpportunityReading Empty = new(Vector3.Zero, 0f, 0, Array.Empty<Opportunity>());

    public int Count(OpportunityKind kind) => Items.Count(o => o.Kind == kind);

    /// <summary>The kinds an NPC has, for the overlay ("request", "approach+situation"); null: none.</summary>
    public string KindsOf(int npcId)
    {
        var kinds = Items.Where(o => o.NpcId == npcId).Select(o => o.Kind).Distinct().ToList();
        return kinds.Count == 0 ? null : string.Join("+", kinds.Select(k => k.ToString().ToLowerInvariant()));
    }

    public string ToLogLine() => string.Create(CultureInfo.InvariantCulture,
        $"{Items.Count} opportunities within {Radius:F0} m on {NpcsNear} NPCs (request {Count(OpportunityKind.Request)}, " +
        $"approach {Count(OpportunityKind.Approach)}, situation {Count(OpportunityKind.Situation)}, " +
        $"hook {Count(OpportunityKind.Hook)})");
}


/// <summary>
/// TALE S5-a (KAR-554, plan §3.1): the opportunities around a point, pure. The game calls it around
/// the player over materialised NPCs and over the NPCs its schedules put on the street; the Perf test
/// over the baked city. Both read the same result, and every item carries its source.
/// </summary>
public static class OpportunityScan
{
    /// <summary>The roadmap's measure: opportunities within 100 m of the player.</summary>
    public const float Radius = 100f;


    /// <param name="npcs">The NPCs that could be met near the centre: visible ones only.</param>
    /// <param name="offerTypeOf">The NPC's S3 offer type, or null.</param>
    /// <param name="walksUpWith">Why the NPC would walk up to the player (an approach), or null.</param>
    /// <param name="pressure">The live pressure records; a situation counts when either side is among <paramref name="npcs"/> within reach.</param>
    /// <param name="requestQuestRunning">While a request quest runs nobody offers (S3 D4): no request then.</param>
    /// <param name="hooks">S5-d: hooks; one counts when its subject NPC is within reach, or for a group's
    /// trouble the nearest member of the group (<paramref name="groupOf"/>).</param>
    public static OpportunityReading Scan(
        Vector3 centre, float radius, IReadOnlyList<OpportunityNpc> npcs,
        Func<int, string> offerTypeOf, Func<int, string> walksUpWith,
        IEnumerable<PressureRecord> pressure, bool requestQuestRunning,
        IEnumerable<Hook> hooks = null, Func<int, int> groupOf = null)
    {
        float r2 = radius * radius;
        var near = new Dictionary<int, float>();
        foreach (var n in npcs)
        {
            float dx = n.Position.X - centre.X, dz = n.Position.Z - centre.Z;
            float d2 = dx * dx + dz * dz;
            if (d2 > r2) continue;
            float d = MathF.Sqrt(d2);
            if (!near.TryGetValue(n.NpcId, out var had) || d < had) near[n.NpcId] = d;
        }

        var items = new List<Opportunity>();
        foreach (var (id, d) in near)
        {
            if (!requestQuestRunning && offerTypeOf?.Invoke(id) is { } type)
                items.Add(new Opportunity(OpportunityKind.Request, id, d, $"NPC {id} offers {type}", type));
            if (walksUpWith?.Invoke(id) is { } why)
                items.Add(new Opportunity(OpportunityKind.Approach, id, d, $"NPC {id} would walk up: {why}"));
        }

        if (pressure != null)
        {
            foreach (var p in pressure)
            {
                bool a = near.TryGetValue(p.AggressorNpcId, out var da);
                bool t = near.TryGetValue(p.TargetNpcId, out var dt);
                if (!a && !t) continue;
                bool aggressorNearer = a && (!t || da <= dt);
                items.Add(new Opportunity(OpportunityKind.Situation,
                    aggressorNearer ? p.AggressorNpcId : p.TargetNpcId, aggressorNearer ? da : dt,
                    $"{p.Storylet}: NPC {p.AggressorNpcId}{_group(p.AggressorGroupId)} on NPC {p.TargetNpcId}" +
                    $"{_group(p.TargetGroupId)} at {p.At:HH:mm}", p.Storylet,
                    aggressorNearer ? p.TargetNpcId : p.AggressorNpcId));
            }
        }

        if (hooks != null)
        {
            var seen = new HashSet<string>();
            foreach (var h in hooks)
            {
                int who = -1;
                float dist = float.MaxValue;
                if (h.SubjectNpcId >= 0)
                {
                    if (near.TryGetValue(h.SubjectNpcId, out var d)) { who = h.SubjectNpcId; dist = d; }
                }
                else if (groupOf != null && h.SubjectGroupId >= 0)
                {
                    foreach (var (id, d) in near)
                        if (groupOf(id) == h.SubjectGroupId && (d < dist || (d == dist && id < who))) { who = id; dist = d; }
                }
                if (who < 0) continue;
                var o = new Opportunity(OpportunityKind.Hook, who, dist, h.Source, h.KindName);
                if (seen.Add(o.Id)) items.Add(o);   // one per NPC and kind: two pressures on one NPC are one hook
            }
        }

        items.Sort((x, y) => x.Distance != y.Distance ? x.Distance.CompareTo(y.Distance)
            : x.Kind != y.Kind ? x.Kind.CompareTo(y.Kind) : x.NpcId.CompareTo(y.NpcId));
        return new OpportunityReading(centre, radius, near.Count, items);
    }


    private static string _group(int groupId) => groupId < 0 ? "" : $" (g{groupId})";
}
