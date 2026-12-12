using System;
using System.Collections.Generic;
using System.Linq;

namespace engine.tale;


/// <summary>
/// What the budget needs to know about one opportunity beyond the scan (S5 plan §3.2, §3.3):
/// whether the player knows its NPC, whether its request is trust-gated, and what counts as "the
/// same" for variety (the request type; the kind for the others).
/// </summary>
public readonly record struct OpportunityTraits(bool Known, bool TrustGated, string Variety, bool TakeSides = false);


/// <summary>What the budget surfaced around the player, and what stays latent within the count radius.</summary>
public sealed record SurfacingReading(StandingLevel Level, IReadOnlyList<Opportunity> Surfaced,
    IReadOnlyList<Opportunity> Latent)
{
    public static readonly SurfacingReading Empty =
        new(StandingLevel.Anonymous, Array.Empty<Opportunity>(), Array.Empty<Opportunity>());

    public bool IsSurfaced(int npcId, OpportunityKind kind) => Surfaced.Any(o => o.NpcId == npcId && o.Kind == kind);

    /// <summary>The kinds an NPC has in the surfaced (or the latent) set, for the overlay; null: none.</summary>
    public string KindsOf(int npcId, bool surfaced)
    {
        var kinds = (surfaced ? Surfaced : Latent).Where(o => o.NpcId == npcId).Select(o => o.Kind).Distinct().ToList();
        return kinds.Count == 0 ? null : string.Join("+", kinds.Select(k => k.ToString().ToLowerInvariant()));
    }

    public string ToLogLine()
    {
        string head = FormattableString.Invariant(
            $"surfaced {Surfaced.Count} / latent {Latent.Count} at {PlayerStandingLevel.Name(Level)}");
        if (Surfaced.Count == 0) return head;
        return head + " (" + string.Join(", ", Surfaced.Select(o => FormattableString.Invariant(
            $"{o.Kind.ToString().ToLowerInvariant()} {o.NpcId} @ {o.Distance:F0} m"))) + ")";
    }
}


/// <summary>
/// TALE S5-b (KAR-555; docs/tale/plans/proposed/TALE-S5-SURFACING.md §3.2, §3.3): choose, don't add.
/// Of the opportunities around the player at most <see cref="Capacity"/> are surfaced within
/// <see cref="CountRadius"/>; the rest stay latent (they still ask when talked to, owner D2).
///
/// - Nothing new is surfaced while <see cref="Capacity"/> or more are surfaced within the count radius.
/// - A surfaced opportunity stays until it ends (no longer in the scan: done, accepted, declined)
///   or the player is beyond <see cref="KeepRadius"/>; it is never replaced by a better one.
/// - One slot is filled per update (the game updates once a second), so markers appear one by one.
/// - Nothing is surfaced while a request quest runs (S3 D4).
/// - A change of the standing level chooses again (S5-c, KAR-556): the mix is the level's, so a set
///   chosen at another level is not kept. The measured level changes rarely (hysteresis).
/// - The choice: people the player knows, then the standing level's mix, then variety, then distance.
///
/// Pure and in memory: a load starts empty and chooses again. The scan it reads must reach
/// <see cref="KeepRadius"/>, or a surfaced opportunity between the radii would count as ended.
/// </summary>
public sealed class SurfacingBudget
{
    /// <summary>Owner D1 (2026-12-09): at most 3 surfaced within 100 m.</summary>
    public const int DefaultCapacity = 3;
    public const float CountRadius = OpportunityScan.Radius;
    public const float KeepRadius = 120f;

    public int Capacity { get; set; } = DefaultCapacity;

    private readonly object _lo = new();
    private readonly HashSet<string> _surfaced = new(StringComparer.Ordinal);
    private SurfacingReading _current = SurfacingReading.Empty;

    /// <summary>The last update's result.</summary>
    public SurfacingReading Current
    {
        get { lock (_lo) return _current; }
    }


    public void Clear()
    {
        lock (_lo)
        {
            _surfaced.Clear();
            _current = SurfacingReading.Empty;
        }
    }


    /// <summary>
    /// May an opportunity of this kind be surfaced at this level (§3.3)? The density stays the same at
    /// every level; the texture changes. Who may ask is not changed (S3's gate): a request not allowed
    /// here is latent and still asks when talked to.
    /// </summary>
    public static bool Allowed(StandingLevel level, Opportunity o, OpportunityTraits t) => o.Kind switch
    {
        // S5-e (§11.1): a take-sides ask only at Entangled; other trust-gated requests from Connected on.
        OpportunityKind.Request => t.TakeSides ? level >= StandingLevel.Entangled
                                   : !t.TrustGated || level >= StandingLevel.Connected,
        OpportunityKind.Approach => true,     // the racket's offer (S4b), at every level
        OpportunityKind.Situation => true,
        OpportunityKind.Hook => level >= StandingLevel.Connected,
        _ => false
    };


    /// <summary>
    /// The mix's preference, lower first (§3.3): below Connected the low-stakes requests lead; from
    /// Connected on trust-gated requests and hooks lead, the society's bigger asks.
    /// </summary>
    public static int MixRank(StandingLevel level, Opportunity o, OpportunityTraits t)
    {
        if (level >= StandingLevel.Connected)
        {
            if (o.Kind == OpportunityKind.Hook || (o.Kind == OpportunityKind.Request && t.TrustGated)) return 0;
            return o.Kind == OpportunityKind.Request ? 1 : 2;
        }
        return o.Kind switch
        {
            OpportunityKind.Request => 0,
            OpportunityKind.Approach => 1,
            _ => 2
        };
    }


    /// <summary>
    /// Bring the surfaced set up to date with a scan around the player (radius ≥ <see cref="KeepRadius"/>)
    /// and return what is surfaced and latent now.
    /// </summary>
    public SurfacingReading Update(OpportunityReading scan, StandingLevel level,
        Func<Opportunity, OpportunityTraits> traitsOf, bool requestQuestRunning)
    {
        scan ??= OpportunityReading.Empty;
        lock (_lo)
        {
            var byId = new Dictionary<string, Opportunity>(StringComparer.Ordinal);
            foreach (var o in scan.Items)
                if (!byId.TryGetValue(o.Id, out var had) || o.Distance < had.Distance) byId[o.Id] = o;

            if (requestQuestRunning || level != _current.Level)
                _surfaced.Clear();
            if (!requestQuestRunning)
            {
                // Ended, accepted, declined, or left behind: gone.
                _surfaced.RemoveWhere(id => !byId.TryGetValue(id, out var o) || o.Distance > KeepRadius);

                int within = _surfaced.Count(id => byId[id].Distance <= CountRadius);
                if (within < Capacity)
                {
                    var traits = new Dictionary<string, OpportunityTraits>(StringComparer.Ordinal);
                    OpportunityTraits T(Opportunity o) =>
                        traits.TryGetValue(o.Id, out var t) ? t : traits[o.Id] = traitsOf?.Invoke(o) ?? default;

                    var shownVarieties = new HashSet<string>(_surfaced.Select(id => T(byId[id]).Variety ?? ""),
                        StringComparer.Ordinal);
                    var best = byId.Values
                        .Where(o => o.Distance <= CountRadius && !_surfaced.Contains(o.Id) && Allowed(level, o, T(o)))
                        .OrderBy(o => T(o).Known ? 0 : 1)
                        .ThenBy(o => MixRank(level, o, T(o)))
                        .ThenBy(o => shownVarieties.Contains(T(o).Variety ?? "") ? 1 : 0)
                        .ThenBy(o => o.Distance)
                        .ThenBy(o => o.Id, StringComparer.Ordinal)
                        .FirstOrDefault();
                    if (best != null) _surfaced.Add(best.Id);
                }
            }

            var surfaced = byId.Values.Where(o => _surfaced.Contains(o.Id))
                .OrderBy(o => o.Distance).ThenBy(o => o.Id, StringComparer.Ordinal).ToList();
            var latent = byId.Values.Where(o => !_surfaced.Contains(o.Id) && o.Distance <= CountRadius)
                .OrderBy(o => o.Distance).ThenBy(o => o.Id, StringComparer.Ordinal).ToList();
            _current = new SurfacingReading(level, surfaced, latent);
            return _current;
        }
    }
}
