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

    /// <summary>0 = to the pickup, 1 = to the delivery point.</summary>
    [JsonInclude] public byte Phase;


    public static RequestQuestData From(PlayerRequest r) => new()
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
        Phase = 0
    };


    public PlayerRequest ToPlayerRequest() => new(Type, RequesterId, ClusterIndex,
        HasPoolRequest ? PoolRequestId : null,
        PickupLocationId, PickupPosition, DeliverLocationId, DeliverPosition,
        AcceptedAt, Deadline);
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

    /** The deadline has passed: the quest fails. */
    public static bool IsOverdue(in RequestQuestData data, DateTime gameNow) => gameNow >= data.Deadline;

    /** The phase a saved quest resumes in. */
    public static string PhaseName(byte phase) => phase == 1 ? "deliver" : "pickup";
}
