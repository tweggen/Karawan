using System;
using System.Collections.Generic;
using System.Linq;

namespace engine.tale;


/// <summary>The hooks S5-d knows (docs/tale/plans/proposed/TALE-S5-SURFACING.md §3.4).</summary>
public enum HookKind
{
    /// <summary>H1: a known NPC's pool request nobody has claimed for half its lifetime.</summary>
    Unclaimed,
    /// <summary>H2: a known NPC, or a group the player has standing with, is pressed (a <see cref="PressureRecord"/>).</summary>
    Pressure,
    /// <summary>H3: a group the player has standing with has a rival above <see cref="GroupAggregate.RivalTension"/>.</summary>
    War
}


/// <summary>
/// Trouble of someone the player knows. <paramref name="SubjectNpcId"/> is the person (-1 when the
/// subject is the group <paramref name="SubjectGroupId"/>: a rumour then names the group, never a
/// stranger). <paramref name="Detail"/> is the request type (H1) or the storylet (H2); the other side is
/// the aggressor (H2) or the rival group (H3). <paramref name="LocationId"/> is where it happens, -1:
/// unknown (the caller then takes where the subject is).
/// </summary>
public sealed record Hook(HookKind Kind, int ClusterIndex, int SubjectNpcId, int SubjectGroupId,
    int LocationId = -1, string Detail = null, int OtherNpcId = -1, int OtherGroupId = -1)
{
    public string KindName => Kind switch
    {
        HookKind.Unclaimed => "unclaimed",
        HookKind.Pressure => "pressure",
        _ => "war"
    };

    public string Source => Kind switch
    {
        HookKind.Unclaimed => $"H1 NPC {SubjectNpcId}'s {Detail} unclaimed",
        HookKind.Pressure => $"H2 {Detail}: NPC {OtherNpcId}{_g(OtherGroupId)} on " +
                             (SubjectNpcId >= 0 ? $"NPC {SubjectNpcId}{_g(SubjectGroupId)}" : $"g{SubjectGroupId}"),
        _ => $"H3 g{SubjectGroupId} at war with g{OtherGroupId}"
    };

    private static string _g(int g) => g < 0 ? "" : $" (g{g})";
}


/// <summary>
/// TALE S5-d (KAR-557, plan §3.4): the three hook detectors, pure. "Known" is the caller's reading:
/// Trust[-1] at the recognised threshold, a favour either way, or the NPC's group at the connected
/// standing; "standing" is a group at the connected standing.
/// </summary>
public static class HookDetector
{
    /// <summary>
    /// H1: open requests (not claimed, not timed out) of known NPCs, at least half their lifetime old.
    /// Types the player can answer (S3's registry) are left out: they reach the player as offers.
    /// </summary>
    public static IEnumerable<Hook> Unclaimed(int clusterIndex, IEnumerable<InteractionRequest> requests,
        Func<int, bool> knows, Func<string, bool> isPlayerRequest, Func<int, int> groupOf, DateTime now)
    {
        if (requests == null) yield break;
        foreach (var r in requests)
        {
            if (r == null || r.ClaimerId.HasValue || r.Timeout <= now || r.EmittedAt > now) continue;
            if (isPlayerRequest?.Invoke(r.Type) == true) continue;
            var life = r.Timeout - r.EmittedAt;
            if (life <= TimeSpan.Zero || now - r.EmittedAt < TimeSpan.FromTicks(life.Ticks / 2)) continue;
            if (!knows(r.RequesterId)) continue;
            yield return new Hook(HookKind.Unclaimed, clusterIndex, r.RequesterId, groupOf?.Invoke(r.RequesterId) ?? -1,
                r.LocationId, r.Type);
        }
    }


    /// <summary>
    /// H2: pressure on a known NPC (the subject is that NPC), else on a group with standing (the
    /// subject is the group).
    /// </summary>
    public static IEnumerable<Hook> Pressure(IEnumerable<PressureRecord> records, Func<int, bool> knows,
        Func<int, bool> groupHasStanding)
    {
        if (records == null) yield break;
        foreach (var p in records)
        {
            if (p == null) continue;
            bool npcKnown = knows(p.TargetNpcId);
            bool groupKnown = !npcKnown && p.TargetGroupId >= 0 && groupHasStanding(p.TargetGroupId);
            if (!npcKnown && !groupKnown) continue;
            yield return new Hook(HookKind.Pressure, p.ClusterIndex, npcKnown ? p.TargetNpcId : -1, p.TargetGroupId,
                -1, p.Storylet, p.AggressorNpcId, p.AggressorGroupId);
        }
    }


    /// <summary>H3: groups with standing whose top rival is above the rival tension, with the rival's id.</summary>
    public static IEnumerable<Hook> War(int clusterIndex, IEnumerable<int> groupIds, IGroupView groups,
        Func<int, bool> groupHasStanding)
    {
        if (groupIds == null || groups == null) yield break;
        foreach (int g in groupIds)
        {
            var a = groups.Get(clusterIndex, g);
            if (a == null || !a.HasRival || a.TopRivalId < 0) continue;
            if (!groupHasStanding(g)) continue;
            yield return new Hook(HookKind.War, clusterIndex, -1, g, a.HangoutLocationId, "war", -1, a.TopRivalId);
        }
    }
}


/// <summary>What a rumour line says (the npc.rumour.* props); <see cref="None"/>: no rumour.</summary>
public sealed record Rumour(string Kind, string Subject, string Place, string Group, Hook Hook)
{
    public static readonly Rumour None = new("", "", "", "", null);
    public bool IsNone => Hook == null;
}


/// <summary>
/// TALE S5-d (plan §3.5c): which hook a speaker would know about - its subject is in the speaker's
/// group, or the speaker trusts the subject at least <see cref="TrustToKnow"/>. Pressure first, then an
/// unclaimed ask, then a war; never the speaker's own trouble (it says that itself).
/// </summary>
public static class RumourChoice
{
    public const float TrustToKnow = 0.5f;

    public static Hook Choose(NpcSchedule speaker, IEnumerable<Hook> hooks, Func<int, int> groupOf)
    {
        if (speaker == null || hooks == null) return null;
        return hooks
            .Where(h => h != null && h.SubjectNpcId != speaker.NpcId && Knows(speaker, h, groupOf))
            .OrderBy(h => h.Kind switch { HookKind.Pressure => 0, HookKind.Unclaimed => 1, _ => 2 })
            .ThenBy(h => h.SubjectNpcId).ThenBy(h => h.SubjectGroupId).ThenBy(h => h.Detail, StringComparer.Ordinal)
            .FirstOrDefault();
    }


    public static bool Knows(NpcSchedule speaker, Hook h, Func<int, int> groupOf)
    {
        int own = speaker.GroupId;
        if (h.SubjectNpcId >= 0)
        {
            if (own >= 0 && (groupOf?.Invoke(h.SubjectNpcId) ?? -1) == own) return true;
            return speaker.Trust != null && speaker.Trust.TryGetValue(h.SubjectNpcId, out var t) && t >= TrustToKnow;
        }
        // A group's trouble: its members and the other side's know.
        return own >= 0 && (own == h.SubjectGroupId || own == h.OtherGroupId);
    }
}
