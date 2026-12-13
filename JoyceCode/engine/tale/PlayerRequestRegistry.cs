using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using static engine.Logger;

namespace engine.tale;

/// <summary>
/// TALE S3-a (KAR-504): a request type the player can answer, from
/// models/nogame.player-requests.json, keyed by request type
/// (docs/tale/plans/proposed/TALE-S3-NPCS-ASK.md §2).
/// </summary>
public class PlayerRequestDefinition
{
    /// <summary>The request type (the key in the JSON), e.g. "food_delivery".</summary>
    [JsonIgnore] public string Type { get; set; }

    /// <summary>"low_stakes" (any player) or "trust_gated" (S3-d).</summary>
    public string Kind { get; set; } = "low_stakes";

    public PlayerRequestNeed Need { get; set; }

    /// <summary>The quest that fulfils it, e.g. "delivery".</summary>
    public string Quest { get; set; }

    public PlayerRequestPickup Pickup { get; set; }

    /// <summary>
    /// Where it is delivered: "home" (the requester's home), or "hangout_or_bar" (S3-d: its
    /// group's hangout, else the nearest bar - a "Drink" social venue - at least
    /// DeliverMinDistance from the pickup).
    /// </summary>
    [JsonPropertyName("deliver_to")] public string DeliverTo { get; set; } = "home";

    /// <summary>Metres a "hangout_or_bar" destination must be from the pickup; a drive, not a step.</summary>
    [JsonPropertyName("deliver_min_distance")] public float DeliverMinDistance { get; set; } = 150f;

    [JsonPropertyName("deadline_game_minutes")] public float DeadlineGameMinutes { get; set; } = 180f;

    [JsonPropertyName("on_success")] public PlayerRequestOutcome OnSuccess { get; set; }
    [JsonPropertyName("on_fail")] public PlayerRequestOutcome OnFail { get; set; }
    [JsonPropertyName("on_decline")] public PlayerRequestOutcome OnDecline { get; set; }

    /// <summary>S3-d: who may be asked at all; null for low-stakes requests.</summary>
    public PlayerRequestGate Gate { get; set; }

    public bool IsTrustGated => string.Equals(Kind, "trust_gated", StringComparison.OrdinalIgnoreCase);

    /// <summary>S5-e (KAR-558): the player is asked to take sides between two groups at war.</summary>
    public bool IsTakeSides => string.Equals(Kind, SideRules.Kind, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// S5-e: asked only of a player the NPC trusts - a trust-gated request or a take-sides ask. What
    /// the surfacing budget, the walk-up, the marker colour and a decline's refused favour read.
    /// </summary>
    public bool IsGated => IsTrustGated || IsTakeSides;

    /// <summary>S5-e: the cash a quest-less ask (side_pay) asks of the player; 0 for every other type.</summary>
    public int Amount { get; set; }

    /// <summary>
    /// S5-e2 (KAR-564): members of the rival group who see the player at the delivery point (25 m, line
    /// of sight) find out at once - who brought the raider (side_drive).
    /// </summary>
    [JsonPropertyName("seen_at_delivery")] public bool SeenAtDelivery { get; set; }
}


/// <summary>Who has the need: roles (none: any), property bounds, and whether it must be walking.</summary>
public class PlayerRequestNeed
{
    public List<string> Roles { get; set; }
    public Dictionary<string, PropertyBound> Properties { get; set; }

    /// <summary>True: only an NPC on its way somewhere has the need (a lift).</summary>
    [JsonPropertyName("in_transit")] public bool InTransit { get; set; }

    /// <summary>S3-d: bounds on the computed desperation (StoryletSelector.ComputeDesperation).</summary>
    public PropertyBound Desperation { get; set; }
}


public class PropertyBound
{
    public float? Min { get; set; }
    public float? Max { get; set; }

    public bool Contains(float v) => (!Min.HasValue || v >= Min.Value) && (!Max.HasValue || v <= Max.Value);
}


/// <summary>
/// Where the quest starts: the nearest location of a type (and shop type) from the requester's
/// home, or "requester" — where the requester stands when it asks (a lift).
/// </summary>
public class PlayerRequestPickup
{
    public const string Requester = "requester";

    /// <summary>S5-e2: the hangout of the group a take-sides ask is against.</summary>
    public const string RivalHangout = "rival_hangout";

    /// <summary>S5-e3: a member of the group a take-sides ask is against - the fight's target, followed.</summary>
    public const string RivalMember = "rival_member";

    /// <summary>S5-e2: the hangout of the asker's own group (deliver_to).</summary>
    public const string OwnHangout = "own_hangout";

    /// <summary>A SpatialModel location type (food shops are "social_venue"), "requester", or (S5-e2) "rival_hangout".</summary>
    public string Location { get; set; }

    [JsonPropertyName("shop_type")] public string ShopType { get; set; }

    /// <summary>How the NPC names it; locations have no names ("the diner").</summary>
    public string Phrase { get; set; }
}


public class PlayerRequestOutcome
{
    /// <summary>The player interaction applied to the requester (help, let_down, ...); null: none.</summary>
    public string Interaction { get; set; }

    /// <summary>Added to the requester's properties, clamped to [0, 1].</summary>
    [JsonPropertyName("requester_properties")] public Dictionary<string, float> RequesterProperties { get; set; }

    /// <summary>Records a done favour on the requester (player_fact.favour_done).</summary>
    public bool Favour { get; set; }

    /// <summary>S5-e: added to every member of the rival group B (clamped to [0, 1]) - it tips the war.</summary>
    [JsonPropertyName("rival_properties")] public Dictionary<string, float> RivalProperties { get; set; }

    /// <summary>S5-e: added to every member of the asker's own group A.</summary>
    [JsonPropertyName("own_properties")] public Dictionary<string, float> OwnProperties { get; set; }

    /// <summary>S5-e: added to the tension between A and B (the war goes on).</summary>
    public float Tension { get; set; }

    /// <summary>S5-e2: a storylet the asker starts next, if its role has it (raid_rival: it raids).</summary>
    [JsonPropertyName("asker_interrupt")] public string AskerInterrupt { get; set; }
}


public class PlayerRequestGate
{
    [JsonPropertyName("trust_min")] public float? TrustMin { get; set; }
    [JsonPropertyName("group_standing_min")] public float? GroupStandingMin { get; set; }
}


/// <summary>
/// The player-answerable request types in file order (an NPC offers the first that applies).
/// Plain data, filled once from the config; read on the logical thread.
/// </summary>
public class PlayerRequestRegistry
{
    private readonly List<PlayerRequestDefinition> _ordered = new();
    private readonly Dictionary<string, PlayerRequestDefinition> _byType = new();

    public IReadOnlyList<PlayerRequestDefinition> InOrder => _ordered;

    public PlayerRequestDefinition Get(string type) =>
        type != null && _byType.TryGetValue(type, out var d) ? d : null;


    public void Add(PlayerRequestDefinition def)
    {
        if (def == null || string.IsNullOrEmpty(def.Type)) return;
        if (_byType.ContainsKey(def.Type)) _ordered.RemoveAll(d => d.Type == def.Type);
        _byType[def.Type] = def;
        _ordered.Add(def);
    }


    private static readonly JsonSerializerOptions _options = new() { PropertyNameCaseInsensitive = true };

    /// <summary>Fill from a JSON object keyed by request type; malformed entries are warned about and skipped.</summary>
    public void LoadFrom(JsonNode node)
    {
        if (node is not JsonObject obj)
        {
            Warning($"TALE: player requests config is not an object, got {node?.GetType().Name ?? "null"}");
            return;
        }
        foreach (var (type, value) in obj)
        {
            try
            {
                var def = value.Deserialize<PlayerRequestDefinition>(_options);
                if (def == null) continue;
                def.Type = type;
                Add(def);
            }
            catch (JsonException e)
            {
                Warning($"TALE: player request '{type}' is malformed and skipped: {e.Message}");
            }
        }
    }


    public static PlayerRequestRegistry FromJson(string json)
    {
        var registry = new PlayerRequestRegistry();
        registry.LoadFrom(JsonNode.Parse(json));
        return registry;
    }
}
