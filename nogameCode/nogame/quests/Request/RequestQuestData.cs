using System;
using System.Numerics;
using System.Text.Json.Serialization;
using engine.tale;

namespace nogame.quests.Request;

/**
 * TALE S3-c (KAR-506): everything a request quest needs, and all that is saved with it.
 * Rebuilt into the engine's PlayerRequest after a load; the quest needs no pool entry, no
 * spatial model and no populated cluster (plan docs/tale/plans/proposed/TALE-S3-NPCS-ASK.md §4.2).
 */
[engine.IsPersistable]
public struct RequestQuestData
{
    [JsonInclude] public string Type;
    [JsonInclude] public int RequesterId;
    [JsonInclude] public int ClusterIndex;
    [JsonInclude] public bool HasPoolRequest;
    [JsonInclude] public int PoolRequestId;
    [JsonInclude] public int PickupLocationId;
    [JsonInclude] public Vector3 PickupPosition;
    [JsonInclude] public int DeliverLocationId;
    [JsonInclude] public Vector3 DeliverPosition;
    [JsonInclude] public DateTime AcceptedAt;
    [JsonInclude] public DateTime Deadline;

    /// <summary>0 = to the pickup, 1 = to the delivery point (for a lift: riding with the passenger).</summary>
    [JsonInclude] public byte Phase;

    /// <summary>
    /// KAR-527: a lift - the requester rides along (registry "quest": "lift"). It starts in phase
    /// 1: pickup and acceptance are the same place, the NPC.
    /// </summary>
    [JsonInclude] public bool IsLift;

    /**
     * TALE S5-e2 (KAR-564, plan §11.3): a take-sides ask - the group it is against, fixed when the player
     * said yes. A save from before has none (HasRivalGroup false): the quest then pays the favour only.
     */
    [JsonInclude] public bool HasRivalGroup;
    [JsonInclude] public int RivalGroupId;

    /** TALE S5-e3 (KAR-565): a fight - the rival member the quest follows, until the player teaches it a lesson. */
    [JsonInclude] public bool HasTarget;
    [JsonInclude] public int TargetNpcId;


    public static RequestQuestData From(PlayerRequest r, bool isLift = false) => new()
    {
        Type = r.Type,
        RequesterId = r.RequesterId,
        ClusterIndex = r.ClusterIndex,
        HasPoolRequest = r.PoolRequestId.HasValue,
        PoolRequestId = r.PoolRequestId ?? 0,
        PickupLocationId = r.PickupLocationId,
        PickupPosition = r.PickupPosition,
        DeliverLocationId = r.DeliverLocationId,
        DeliverPosition = r.DeliverPosition,
        AcceptedAt = r.AcceptedAt,
        Deadline = r.Deadline,
        IsLift = isLift,
        Phase = isLift ? (byte)1 : (byte)0,
        HasRivalGroup = r.RivalGroupId >= 0,
        RivalGroupId = r.RivalGroupId >= 0 ? r.RivalGroupId : 0,
        HasTarget = r.TargetNpcId >= 0,
        TargetNpcId = r.TargetNpcId >= 0 ? r.TargetNpcId : 0
    };


    public PlayerRequest ToPlayerRequest() => new(Type, RequesterId, ClusterIndex,
        HasPoolRequest ? PoolRequestId : null,
        PickupLocationId, PickupPosition, DeliverLocationId, DeliverPosition,
        AcceptedAt, Deadline, HasRivalGroup ? RivalGroupId : -1, HasTarget ? TargetNpcId : -1);
}


/**
 * KAR-531: what the request quest and its passenger report, as plain events a test script can
 * expect (docs/roadmap/done/HEADLESS-GAME-SCRIPTS.md §2.2). Cheap; on in the shipped game.
 */
public static class RequestQuestEvents
{
    /** Code: "pickup" or "deliver", as the quest enters the phase. */
    public const string Phase = "quest.request.phase";
    /**
     * KAR-533: code "success" or "failed", as the quest ends - quest.deactivated carries only the
     * quest id.
     */
    public const string Ended = "quest.request.ended";
    /** Code: "created" (the stand-in exists) or "handedOver" (the real NPC took over). */
    public const string Passenger = "quest.request.passenger";
    /** Code: the NPC id. */
    public const string NpcHeld = "tale.npc.held";
    public const string NpcReleased = "tale.npc.released";

    private static readonly object _lo = new();
    private static engine.tale.TaleManager _reportingFor;

    /**
     * KAR-537: report <paramref name="tm"/>'s holds and releases as events, once per TaleManager.
     * The module subscribed in its frame hook - and after a load the restored quest's hook ran
     * first and held its passenger before anyone listened. Whoever holds calls this first.
     */
    public static void EnsureReporting(engine.tale.TaleManager tm)
    {
        if (tm == null) return;
        lock (_lo)
        {
            if (ReferenceEquals(_reportingFor, tm)) return;
            _reportingFor = tm;
        }
        tm.NpcHeld += id => Push(NpcHeld, id.ToString());
        tm.NpcReleased += id => Push(NpcReleased, id.ToString());
    }


    public static void Push(string type, string code)
    {
        try { engine.I.Get<engine.news.EventQueue>().Push(new engine.news.Event(type, code)); }
        catch (System.Exception) { /* no event queue (unit tests): nobody listens */ }
    }
}


/** What the request quest shows and when it is over; pure, so it is testable without the game. */
public static class RequestQuestRules
{
    public const string QuestId = "nogame.quests.Request.Quest";

    public static string TitleOf(string type) => type switch
    {
        "food_delivery" => "Food delivery",
        "lift_home" => "A lift home",
        "help_request" => "Someone in trouble",
        _ => "A favour"
    };

    public static string DescriptionOf(string type) => type switch
    {
        "food_delivery" => "Pick up food at the diner and bring it to their home.",
        "lift_home" => "Pick them up and drive them home.",
        "help_request" => "Pick them up and get them where they need to be.",
        _ => "Do what was asked."
    };

    /**
     * KAR-513 (d): the on-screen countdown, in game time like the HUD clock: "Food delivery:
     * 2h 05m left", minutes only under an hour, "due" once it is up.
     */
    public static string CountdownText(in RequestQuestData data, DateTime gameNow)
    {
        var left = data.Deadline - gameNow;
        string title = TitleOf(data.Type);
        if (left <= TimeSpan.Zero) return $"{title}: due";
        int minutes = (int)Math.Ceiling(left.TotalMinutes);
        return minutes >= 60
            ? $"{title}: {minutes / 60}h {minutes % 60:00}m left"
            : $"{title}: {minutes}m left";
    }

    /** The countdown turns red in its last stretch. */
    public static bool IsUrgent(in RequestQuestData data, DateTime gameNow) =>
        data.Deadline - gameNow < TimeSpan.FromMinutes(15);


    /** The deadline has passed: the quest fails. */
    public static bool IsOverdue(in RequestQuestData data, DateTime gameNow) => gameNow >= data.Deadline;

    /** KAR-527: the passenger's line as the ride ends. */
    public static string PassengerLine(bool success) => success
        ? "That's me. Thanks for the lift."
        : "I'll walk from here.";


    /** The phase a saved quest resumes in. */
    public static string PhaseName(byte phase) => phase == 1 ? "deliver" : "pickup";
}
