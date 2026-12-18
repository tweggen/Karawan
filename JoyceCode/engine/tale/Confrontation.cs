using System;
using System.Collections.Generic;
using System.Linq;

namespace engine.tale;


/**
 * TALE S4b (KAR-541; docs/tale/plans/proposed/TALE-S4B-CONFRONTATION.md §2.1): who confronts the
 * player. Pure, so the arithmetic is testable without the game.
 *
 * Why temperament and not anger: anger starts at 0-0.1, fear at 0.05-0.2, and every act of the
 * player raises fear more than anger (a punch +0.25 fear, +0.15 anger) - a victim is always more
 * afraid than angry. Whether it hits back is its FightStyle (KAR-585: its group's type, else its
 * role's nature, RoleDefinition.OnAssault), bounded by a fear ceiling the police style ignores.
 */
/** KAR-600 (combat C1): the phases of an NPC's strike. */
public enum StrikeStep
{
    /** Drawing the fist back: the tell. A punch that lands now breaks it off. */
    WindUp,
    /** The arm comes forward; the hit is tested StrikeContactSeconds in. */
    Strike,
    Done
}


/** KAR-601 (combat C2): what one NPC strike did to the player. */
public enum StrikeResult
{
    /** Out of reach or turned away; the player did nothing about it. */
    Missed,
    Hit,
    /** The player dodged it: inside the dodge's invulnerable moment, or dashed out of reach. */
    Dodged,
    /** KAR-602 (combat C3): the player's guard took it - stamina, no health. */
    Blocked,
    /** KAR-602: a block started just before the hit test - no cost, the attacker staggers. */
    Parried,
    /** KAR-602: blocked with no stamina left - it lands in full and the player flinches. */
    GuardBroken
}


public static class ConfrontationRules
{
    /** Above this fear an NPC does not start or keep up a fight; it flees. */
    public const float FearCeiling = 0.5f;

    /** T2: a grudge-holder confronts the player within this distance (metres). */
    public const float GrudgeRange = 15f;

    /** T2: trust in the player at or below this is "feared" (PlayerStandingLevel). */
    public const float GrudgeTrust = 0.05f;

    /** A confrontation ends when the player gets this far away (metres). */
    public const float BreakOffDistance = 30f;

    /** ...or after this long without a strike (seconds). */
    public const float TimeoutSeconds = 30f;

    /** The NPC turns to the player for this long before it moves (seconds). */
    public const float NoticeSeconds = 0.5f;

    /** It closes in to this distance (metres) and strikes. */
    public const float StrikeRange = 1.3f;

    /** S4b B-b (KAR-545): the strike lands if the player is this close (metres)... */
    public const float StrikeReach = 1.6f;

    /** ...and within this angle either side of the attacker's facing (degrees). */
    public const float StrikeHalfAngleDegrees = 60f;

    /** Damage per strike on the player's 1000 (owner D4: ten strikes knock out). */
    public const int StrikeDamage = 100;

    /**
     * The punch clip's arm comes forward from frame 15 (where the player's punch starts too); its
     * frames 0-15 draw the fist back (measured on the baked clip: the right wrist travels one way
     * up to frame 15 and turns there). KAR-600 (combat C1): they are the wind-up.
     */
    public const ushort StrikeStartFrame = 15;

    /** KAR-600: the strike winds up this long before the arm comes forward (seconds)... */
    public const float WindUpSeconds = 0.5f;

    /** ...drawing back for this long, holding the cocked fist for the rest of it. */
    public const float WindUpDrawSeconds = 0.4f;

    /** The strike is tested this long after the arm comes forward (seconds). */
    public const float StrikeContactSeconds = 0.1f;

    /** The arm comes back this long after the hit test (seconds). */
    public const float RecoverySeconds = 0.4f;

    /** A strike lasts this long from its wind-up (seconds)... */
    public const float StrikeSeconds = WindUpSeconds + StrikeContactSeconds + RecoverySeconds;

    /** ...and the next one comes this long after its start (seconds; 1.2 before KAR-600). */
    public const float StrikeInterval = 1.8f;

    /** B-c (KAR-546): a punch that lands stops the attacker this long and pushes it back this far. */
    public const float StaggerSeconds = 0.4f;
    public const float StaggerPushback = 0.5f;

    /** Knocked out (owner D1): the screen fades this long; the player gets up with this health. */
    public const float KnockoutSeconds = 3f;
    public const int HealthAfterKnockout = 300;

    /** The attacker takes this share of the player's cash (owner D1; nothing in the ship). */
    public const float MuggingShare = 0.2f;


    /**
     * Does a strike from <paramref name="attacker"/> facing <paramref name="forward"/> land on
     * the player at <paramref name="player"/>? Flat distance and angle; logical, not a contact
     * (plan §2.3: no NPC hand, and a resting body can miss a contact, KAR-538).
     */
    public static bool StrikeLands(System.Numerics.Vector3 attacker, System.Numerics.Vector3 forward,
        System.Numerics.Vector3 player)
    {
        var to = (player - attacker) with { Y = 0f };
        var fwd = forward with { Y = 0f };
        float d = to.Length();
        if (d > StrikeReach) return false;
        if (d < 1e-3f) return true;
        if (fwd.LengthSquared() < 1e-6f) return false;
        float cos = System.Numerics.Vector3.Dot(to / d, System.Numerics.Vector3.Normalize(fwd));
        return cos >= MathF.Cos(StrikeHalfAngleDegrees * MathF.PI / 180f);
    }

    /**
     * KAR-601 (combat C2, plan §2.4b): the outcome of a strike whose hit test
     * (<paramref name="lands"/>, StrikeLands) runs while the player is <paramref name="invulnerable"/>
     * (the first moment of a dodge) or <paramref name="dashing"/> (anywhere in it). Invulnerable
     * beats a hit; a strike that misses a dashing player was dodged, not just missed.
     */
    public static StrikeResult StrikeOutcome(bool lands, bool invulnerable, bool dashing)
        => StrikeOutcome(lands, invulnerable, dashing, blockingFor: -1f, covered: false, hasStamina: true);


    /**
     * KAR-602 (combat C3, plan §2.3, §2.4b): the outcome with the player's guard.
     * <paramref name="blockingFor"/> is how long the player has been blocking (negative: not
     * blocking); <paramref name="covered"/> whether the attacker stands within the guard's
     * ±BlockHalfAngleDegrees (BlockCovers); <paramref name="hasStamina"/> whether any is left.
     *
     *   - A dodge beats everything, a strike that does not land needs no guard.
     *   - A covering block started at most ParryWindowSeconds before the hit test parries;
     *   - an older one blocks while there is stamina, and breaks at 0.
     *   - A block that does not cover the attacker (struck from the side or behind) is a hit.
     */
    public static StrikeResult StrikeOutcome(bool lands, bool invulnerable, bool dashing,
        float blockingFor, bool covered, bool hasStamina)
    {
        if (invulnerable) return StrikeResult.Dodged;
        if (!lands) return dashing ? StrikeResult.Dodged : StrikeResult.Missed;
        if (blockingFor >= 0f && covered)
        {
            if (blockingFor <= ParryWindowSeconds) return StrikeResult.Parried;
            return hasStamina ? StrikeResult.Blocked : StrikeResult.GuardBroken;
        }
        return StrikeResult.Hit;
    }


    /**
     * KAR-602: does the guard of a player at <paramref name="player"/> facing
     * <paramref name="playerForward"/> cover a strike from <paramref name="attacker"/>? Flat angle
     * only, within ±BlockHalfAngleDegrees; an attacker standing on the player covers.
     */
    public static bool BlockCovers(System.Numerics.Vector3 player, System.Numerics.Vector3 playerForward,
        System.Numerics.Vector3 attacker)
    {
        var to = (attacker - player) with { Y = 0f };
        var fwd = playerForward with { Y = 0f };
        float d = to.Length();
        if (d < 1e-3f) return true;
        if (fwd.LengthSquared() < 1e-6f) return false;
        float cos = System.Numerics.Vector3.Dot(to / d, System.Numerics.Vector3.Normalize(fwd));
        return cos >= MathF.Cos(BlockHalfAngleDegrees * MathF.PI / 180f) - 1e-5f;
    }


    /** KAR-602: the guard covers strikes from within this of the player's facing (degrees). */
    public const float BlockHalfAngleDegrees = 70f;

    /** KAR-602: a block started at most this long before the hit test parries (seconds). */
    public const float ParryWindowSeconds = 0.2f;

    /** KAR-602: a parried attacker staggers this long (an ordinary landed punch: StaggerSeconds). */
    public const float ParryStaggerSeconds = 1.2f;

    /** KAR-602: the player's next landed punch in a parry's stagger does this many punches' damage. */
    public const float RiposteFactor = 2f;

    /** KAR-602: a strike that lands (not blocked, not dodged) stops the player this long. */
    public const float FlinchSeconds = 0.3f;


    /** KAR-600: where a strike is, <paramref name="t"/> seconds after its wind-up started. */
    public static StrikeStep StepAt(float t) =>
        t < WindUpSeconds ? StrikeStep.WindUp
        : t < StrikeSeconds ? StrikeStep.Strike
        : StrikeStep.Done;


    /** KAR-600: is the hit tested at <paramref name="t"/>, from the wind-up's start? */
    public static bool IsContactDue(float t) => t >= WindUpSeconds + StrikeContactSeconds;


    /**
     * KAR-600: the punch clip's frame during the wind-up: its draw-back (0 to StrikeStartFrame)
     * spread over WindUpDrawSeconds, then held at the cocked fist.
     */
    public static ushort WindUpFrame(float t)
    {
        if (t <= 0f) return 0;
        if (t >= WindUpDrawSeconds) return StrikeStartFrame;
        return (ushort)MathF.Round(StrikeStartFrame * t / WindUpDrawSeconds);
    }


    /**
     * KAR-600: the attacker keeps turning to the player while it draws back, and commits once the
     * fist is cocked - so stepping aside in the last moment of the wind-up makes it miss.
     */
    public static bool TracksPlayer(float t) => t < WindUpDrawSeconds;


    /** 18 km/h - below the running player's 22 km/h: who runs gets away. */
    public const float ApproachSpeed = 18f / 3.6f;

    /** An NPC that confronted the player does not again for this long (game time). */
    public static readonly TimeSpan Cooldown = TimeSpan.FromHours(2);

    public const string FactHitMe = "player_fact.hit_me";
    public const string FactRanMeOver = "player_fact.ran_me_over";


    static float _fear(NpcSchedule npc) =>
        npc?.Properties != null && npc.Properties.TryGetValue("fear", out var f) ? f : 0.5f;


    static bool _has(NpcSchedule npc, string fact) =>
        npc?.Properties != null && npc.Properties.TryGetValue(fact, out var v) && v >= 1f;


    /*
     * KAR-585: may an NPC of this style start a fight now? Below the fear ceiling - or whatever its
     * fear, for a style that starts despite it (police, owner D2). No style: it never fights.
     */
    static bool _mayStart(NpcSchedule npc, FightStyle style) =>
        npc != null && style != null && (style.StartsDespiteFear || _fear(npc) <= FearCeiling);


    /**
     * T1: the player just hit <paramref name="npc"/> (its fear already includes the hit): does it hit
     * back? <paramref name="style"/> is FightStyles.For the NPC (KAR-585: by group, then role).
     */
    public static bool Fights(NpcSchedule npc, FightStyle style) => _mayStart(npc, style);


    /**
     * T2: does <paramref name="npc"/> hold a grudge it would act on? (Distance and limits are the caller's.)
     * A hit or a run-over while its trust is at most GrudgeTrust - or, S5-e (owner, 2026-12-12), having
     * found out that the player acted against its group: the traitor is hunted while the NPC's trust
     * is below SideRules.BetrayalGrudgeTrust.
     */
    public static bool HoldsGrudge(NpcSchedule npc, FightStyle style)
    {
        if (!_mayStart(npc, style)) return false;
        if (!PlayerTrust.Knows(npc)) return false;
        float trust = PlayerTrust.Get(npc);
        if ((_has(npc, FactHitMe) || _has(npc, FactRanMeOver)) && trust <= GrudgeTrust) return true;
        return _has(npc, SideRules.FactSidedAgainst) && trust < SideRules.BetrayalGrudgeTrust;
    }


    /** T3 (B-d, KAR-547): groupmates within this distance of the instigator back it up (metres). */
    public const float BackupRange = 25f;

    /** T3: ...if the player's standing with their group is at most this (S1; -0.5 after one punch). */
    public const float BackupStanding = -0.3f;


    /** T3: does <paramref name="npc"/>, whatever its role, back up a groupmate fighting the player? */
    public static bool BacksUp(NpcSchedule npc, float groupStanding) =>
        npc != null && npc.GroupId >= 0 && groupStanding <= BackupStanding && _fear(npc) <= FearCeiling;


    /** T4 (KAR-548): does <paramref name="npc"/> enforce its group's racket - a fighter (KAR-585: by its style), fear low, the player refused? */
    public static bool EnforcesRacket(NpcSchedule npc, FightStyle style, RacketStatus groupStatus) =>
        npc != null && npc.GroupId >= 0 && _mayStart(npc, style) && groupStatus == RacketStatus.Refused;


    /** Is <paramref name="npc"/> too afraid to go on? */
    public static bool TooAfraid(NpcSchedule npc) => _fear(npc) > FearCeiling;


    /**
     * KAR-585: does <paramref name="npc"/>, fighting with <paramref name="style"/>, break off a running
     * fight for fear now? Only a style that flees on fear does (police do not, owner D2). An NPC with
     * no style - a backup of any role (T3) - keeps S4b's rule.
     */
    public static bool BreaksOffInFear(NpcSchedule npc, FightStyle style) =>
        (style?.FleesOnFear ?? true) && TooAfraid(npc);
}


/**
 * TALE S4b: who is fighting the player now, and who did lately. KAR-588 (TALE-FIGHT-STRATEGIES.md
 * §3.4; was ConfrontationBook): the fight running now is a FightEncounter - one at a time - with a
 * lead, the backups its join policy lets in, and the attack tokens. Every end stamps the cooldown,
 * whatever started it. Thread-safe; in memory only (a fight is transient).
 */
public sealed class FightBook
{
    /** One encounter at a time: no new lead while anyone still fights. */
    public const int MaxInstigators = 1;

    private readonly object _lo = new();
    private readonly Dictionary<int, DateTime> _ended = new();
    private FightEncounter _current;
    private int _nextId = 1;


    /** The encounter running now, or null. Read its getters only; the book changes it. */
    public FightEncounter Current { get { lock (_lo) return _current; } }

    /** The running encounter's id, or 0 when none runs. */
    public int CurrentId { get { lock (_lo) return _current?.Id ?? 0; } }

    /** Who started the fight now running, while it still fights (-1 when none): the one who takes the cash on a knockout. */
    public int Instigator { get { lock (_lo) return _current?.Lead ?? -1; } }


    public bool IsActive(int npcId) { lock (_lo) return _current?.Has(npcId) == true; }

    /** Who is fighting the player now. */
    public List<int> ActiveIds() { lock (_lo) return _current?.Participants.Select(p => p.NpcId).ToList() ?? new List<int>(); }

    public int ActiveCount { get { lock (_lo) return _current?.Count ?? 0; } }

    /** <paramref name="npcId"/>'s role in the running encounter, or null. */
    public FightRole? RoleOf(int npcId) { lock (_lo) return _current?.RoleOf(npcId); }


    public bool InCooldown(int npcId, DateTime gameNow)
    {
        lock (_lo) return _cooling(npcId, gameNow);
    }


    private bool _cooling(int npcId, DateTime gameNow) =>
        _ended.TryGetValue(npcId, out var at) && gameNow >= at && gameNow < at + ConfrontationRules.Cooldown;


    /**
     * Start an encounter led by <paramref name="npcId"/>, if none runs and it is not cooling down;
     * <paramref name="joinPolicy"/> decides who may join it (null: nobody). False otherwise.
     */
    public bool TryBegin(int npcId, DateTime gameNow, IFightJoinPolicy joinPolicy = null)
    {
        lock (_lo)
        {
            if (_current != null || _cooling(npcId, gameNow)) return false;
            _current = new FightEncounter(_nextId++, npcId, gameNow, joinPolicy);
            return true;
        }
    }


    /**
     * T3 (B-d): join encounter <paramref name="encounterId"/> as a backup - if it still runs, its lead
     * still fights, its policy has room, and <paramref name="npcId"/> is not cooling down. The id
     * keeps a call from an encounter that has ended from adding the NPC to the next one.
     */
    public bool TryBeginBackup(int npcId, DateTime gameNow, int encounterId)
    {
        lock (_lo)
        {
            if (_current == null || _current.Id != encounterId || _cooling(npcId, gameNow)) return false;
            return _current.TryJoin(npcId);
        }
    }


    /** May <paramref name="npcId"/> strike now? It takes one of the encounter's AttackTokens, or holds one already. */
    public bool TryTakeAttackToken(int npcId)
    {
        lock (_lo) return _current?.TryTakeToken(npcId) == true;
    }


    /** The strike is over (or broken off): its token is free for the next. */
    public void ReleaseAttackToken(int npcId)
    {
        lock (_lo) _current?.ReleaseToken(npcId);
    }


    /** KAR-589: <paramref name="npcId"/>'s fight health now, as a share of its maximum, for its allies' tactics. */
    public void ReportFightHealth(int npcId, float share)
    {
        lock (_lo) _current?.ReportHealth(npcId, share);
    }


    /**
     * KAR-589: what <paramref name="npcId"/>'s tactic reads of the encounter - its role, its allies
     * and their health, and whether an attack token is free for it. Not in the encounter: a lead
     * alone with every token free.
     */
    public (FightRole role, int allies, float alliesHealth, bool tokenFree) SituationOf(int npcId)
    {
        lock (_lo)
        {
            if (_current == null || !_current.Has(npcId)) return (FightRole.Lead, 0, 1f, true);
            var (allies, health) = _current.AlliesOf(npcId);
            return (_current.RoleOf(npcId) ?? FightRole.Lead, allies, health, _current.TokenFreeFor(npcId));
        }
    }


    /** End it for <paramref name="npcId"/>; stamps the cooldown. Harmless for an NPC that was not fighting. */
    public void End(int npcId, DateTime gameNow, string reason = null)
    {
        lock (_lo)
        {
            if (_current == null || !_current.Leave(npcId, reason)) return;
            _ended[npcId] = gameNow;
            if (_current.IsOver) _current = null;
        }
    }
}
