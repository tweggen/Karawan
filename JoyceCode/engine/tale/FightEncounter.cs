using System;
using System.Collections.Generic;
using System.Linq;

namespace engine.tale;


/** KAR-588: whose side a participant fights on. Only against the player for now. */
public enum FightSide
{
    AgainstPlayer
}


/** KAR-588: a participant's part in an encounter. Later: Caller (stays back and calls others). */
public enum FightRole
{
    /** The one who started it - the instigator, who takes the cash on a knockout. */
    Lead,
    /** Joined through the encounter's join policy. */
    Backup
}


public sealed record FightParticipant(int NpcId, FightRole Role, FightSide Side);


/**
 * KAR-588 (docs/tale/plans/proposed/TALE-FIGHT-STRATEGIES.md §3.4): a fight as a whole - who takes
 * part, on which side and in which role, against whom, since when, why it ended, and the attack
 * tokens: how many participants may strike at the same moment. The soulslike rule that keeps a
 * group fight readable: opponents take turns instead of all hitting at once.
 *
 * Pure and in memory (a fight is never saved). FightBook owns the one running now and does every
 * change under its lock; the getters return copies.
 */
public sealed class FightEncounter
{
    /** How many participants may strike at once (plan §3.4: 2, today's behaviour in practice). */
    public const int AttackTokens = 2;

    public int Id { get; }
    /** Whom it is fought against: the player (PlayerTrust.Key). */
    public int Target { get; }
    public DateTime StartedAt { get; }
    /** Who may join, and how many (chosen by the lead's group type, then its role). Null: nobody joins. */
    public IFightJoinPolicy JoinPolicy { get; }
    /** Why it ended: the last participant's end reason; null while it runs. */
    public string EndReason { get; private set; }

    private readonly List<FightParticipant> _participants = new();
    private readonly HashSet<int> _striking = new();
    /** KAR-589: each participant's fight health as a share of its maximum, as it last reported it. */
    private readonly Dictionary<int, float> _health = new();


    public FightEncounter(int id, int leadId, DateTime startedAt, IFightJoinPolicy joinPolicy, int target = PlayerTrust.Key)
    {
        Id = id;
        Target = target;
        StartedAt = startedAt;
        JoinPolicy = joinPolicy;
        _participants.Add(new FightParticipant(leadId, FightRole.Lead, FightSide.AgainstPlayer));
    }


    public IReadOnlyList<FightParticipant> Participants => _participants.ToList();
    public int Count => _participants.Count;
    public bool IsOver => EndReason != null;
    public bool Has(int npcId) => _participants.Any(p => p.NpcId == npcId);
    public FightRole? RoleOf(int npcId) => _participants.FirstOrDefault(p => p.NpcId == npcId)?.Role;

    /** The lead's id while it still fights; -1 once it left. */
    public int Lead => _participants.FirstOrDefault(p => p.Role == FightRole.Lead)?.NpcId ?? -1;

    /** Who holds an attack token now. */
    public IReadOnlyCollection<int> Striking => _striking.ToList();


    /** Join as a backup: while the lead still fights, and within the policy's MaxBackups. */
    internal bool TryJoin(int npcId)
    {
        if (IsOver || Has(npcId) || Lead < 0 || JoinPolicy == null) return false;
        if (_participants.Count(p => p.Role == FightRole.Backup) >= JoinPolicy.MaxBackups) return false;
        _participants.Add(new FightParticipant(npcId, FightRole.Backup, FightSide.AgainstPlayer));
        return true;
    }


    /** <paramref name="npcId"/> may strike now: it holds a token already, or one is free. */
    internal bool TryTakeToken(int npcId)
    {
        if (!Has(npcId)) return false;
        if (_striking.Contains(npcId)) return true;
        if (_striking.Count >= AttackTokens) return false;
        _striking.Add(npcId);
        return true;
    }


    internal void ReleaseToken(int npcId) => _striking.Remove(npcId);


    /** KAR-589: an attack token is free, or <paramref name="npcId"/> holds one - the tactic's TokenFree. */
    public bool TokenFreeFor(int npcId) => _striking.Contains(npcId) || _striking.Count < AttackTokens;


    /** KAR-589: <paramref name="npcId"/>'s fight health now, as a share of its maximum (0..1). */
    internal void ReportHealth(int npcId, float share)
    {
        if (Has(npcId)) _health[npcId] = Math.Clamp(share, 0f, 1f);
    }


    /**
     * KAR-589: the other participants still in it, and their mean fight health as a share of their
     * maximum - 1 for one that has not reported yet, and 1 when there are none.
     */
    public (int count, float health) AlliesOf(int npcId)
    {
        int count = 0;
        float sum = 0f;
        foreach (var p in _participants)
        {
            if (p.NpcId == npcId) continue;
            count++;
            sum += _health.TryGetValue(p.NpcId, out var h) ? h : 1f;
        }
        return (count, count == 0 ? 1f : sum / count);
    }


    /** <paramref name="npcId"/> leaves; returns false if it was not in it. The last one out ends it. */
    internal bool Leave(int npcId, string reason)
    {
        int i = _participants.FindIndex(p => p.NpcId == npcId);
        if (i < 0) return false;
        _participants.RemoveAt(i);
        _striking.Remove(npcId);
        _health.Remove(npcId);
        if (_participants.Count == 0) EndReason = reason ?? "ended";
        return true;
    }
}


/**
 * KAR-588 (plan §3.4): who joins an NPC's fight, one policy per kind of group. A new policy (a gang
 * calling members from its hangout, police calling a patrol car) plugs in here without touching the
 * entity strategy.
 */
public interface IFightJoinPolicy
{
    string Id { get; }
    /** How far from the lead an NPC is called (metres). */
    float Range { get; }
    /** How many may join the lead. */
    int MaxBackups { get; }
    /** Is <paramref name="candidate"/> called into <paramref name="lead"/>'s fight (if within Range)? */
    bool Calls(NpcSchedule lead, NpcSchedule candidate, RoleDefinition candidateRole);
    /** Does a called <paramref name="candidate"/> join? <paramref name="groupStanding"/>: the player's standing with its group. */
    bool Joins(NpcSchedule candidate, float groupStanding);
}


/**
 * S4b T3 (KAR-547), moved: materialised groupmates within 25 m join when the player's standing with
 * the group is at most -0.3 and the mate's fear at most the ceiling (ConfrontationRules.BacksUp).
 */
public sealed class GangBackup : IFightJoinPolicy
{
    public static readonly GangBackup Instance = new();
    public string Id => "gang";
    public float Range => ConfrontationRules.BackupRange;
    public int MaxBackups => 2;

    public bool Calls(NpcSchedule lead, NpcSchedule candidate, RoleDefinition candidateRole) =>
        lead != null && candidate != null && candidate.NpcId != lead.NpcId && lead.GroupId >= 0
        && candidate.GroupId == lead.GroupId && candidate.ClusterIndex == lead.ClusterIndex;

    public bool Joins(NpcSchedule candidate, float groupStanding) =>
        ConfrontationRules.BacksUp(candidate, groupStanding);
}


/**
 * KAR-588 (owner, 2026-12-16: fights that involve police members): any police officer within 40 m
 * joins, whatever its group - police help police - and so does a member of the lead's own unit.
 * Always: neither fear nor the player's standing stops an officer (owner D2).
 */
public sealed class PoliceBackup : IFightJoinPolicy
{
    public static readonly PoliceBackup Instance = new();
    public const float PoliceRange = 40f;
    public string Id => "police";
    public float Range => PoliceRange;
    public int MaxBackups => 2;

    public bool Calls(NpcSchedule lead, NpcSchedule candidate, RoleDefinition candidateRole) =>
        lead != null && candidate != null && candidate.NpcId != lead.NpcId
        && (candidateRole?.Id == FightStyles.PoliceRole
            || (lead.GroupId >= 0 && candidate.GroupId == lead.GroupId && candidate.ClusterIndex == lead.ClusterIndex));

    public bool Joins(NpcSchedule candidate, float groupStanding) => candidate != null;
}


/** KAR-588: which join policy an NPC's fight has - its group's type first, then its role, as FightStyles.For. */
public static class FightJoinPolicies
{
    /**
     * A gang calls its own; a patrol unit and a police officer call police; any other grouped NPC
     * calls its groupmates as S4b did (T3: "a group backs up its own"); an NPC in no group calls nobody.
     */
    public static IFightJoinPolicy For(NpcSchedule npc, RoleDefinition role, string groupType)
    {
        if (npc == null) return null;
        if (groupType == FightStyles.GangGroupType) return GangBackup.Instance;
        if (groupType == FightStyles.PoliceGroupType) return PoliceBackup.Instance;
        if (role?.Id == FightStyles.PoliceRole) return PoliceBackup.Instance;
        return npc.GroupId >= 0 ? GangBackup.Instance : null;
    }
}
