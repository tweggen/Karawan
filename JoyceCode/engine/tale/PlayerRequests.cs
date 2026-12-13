using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using static engine.Logger;

namespace engine.tale;

/// <summary>
/// What an NPC would ask the player right now (TALE S3-a). Positions are captured when the
/// offer is made, because the spatial model goes with the cluster.
/// </summary>
public sealed record PlayerOffer(
    int RequesterId, string Type, int? PoolRequestId,
    int PickupLocationId, Vector3 PickupPosition, string PickupPhrase,
    int DeliverLocationId, Vector3 DeliverPosition, string DeliverPhrase = "home",
    int RivalGroupId = -1, int Amount = 0, int TargetNpcId = -1)
{
    /// <summary>S5-e: an ask to take sides against <see cref="RivalGroupId"/>.</summary>
    public bool IsTakeSides => RivalGroupId >= 0;
}


/// <summary>
/// A request the player accepted: everything its quest needs, and all that is saved with it
/// (DeliveryQuestData, S3-c). The pool entry is not needed after acceptance.
/// </summary>
public sealed record PlayerRequest(
    string Type, int RequesterId, int ClusterIndex, int? PoolRequestId,
    int PickupLocationId, Vector3 PickupPosition,
    int DeliverLocationId, Vector3 DeliverPosition,
    DateTime AcceptedAt, DateTime Deadline, int RivalGroupId = -1, int TargetNpcId = -1);


/// <summary>
/// TALE S3-a: favours between the player and NPCs, kept as player_fact counters on the NPC
/// (saved with its Properties). The player's side is the same record read the other way.
/// </summary>
public static class PlayerFavours
{
    /// <summary>The player fulfilled a request for this NPC (count).</summary>
    public const string Done = "player_fact.favour_done";

    /// <summary>The player refused this NPC a trust-gated request (count; trust only, not a direction).</summary>
    public const string Refused = "player_fact.favour_refused";

    /// <summary>The player owes this NPC a favour (count; no writer before S4/S5).</summary>
    public const string OwedByPlayer = "player_fact.favour_owed_player";

    public static float Count(NpcSchedule npc, string key) =>
        npc?.Properties != null && npc.Properties.TryGetValue(key, out var v) ? v : 0f;

    /// <summary>A favour owed in either direction — what the standing level counts.</summary>
    public static bool HasOwed(NpcSchedule npc) => Count(npc, Done) > 0f || Count(npc, OwedByPlayer) > 0f;

    internal static void Add(NpcSchedule npc, string key)
    {
        npc.Properties ??= new Dictionary<string, float>();
        npc.Properties[key] = Count(npc, key) + 1f;
    }
}


/// <summary>
/// TALE S3-a (KAR-504): NPCs ask the player
/// (docs/tale/plans/proposed/TALE-S3-NPCS-ASK.md §2, §4). An offer comes from the NPC's
/// need, or from its own open request in the cluster's pool; NPC claims always win. The
/// player's claim uses <see cref="InteractionPool.PlayerClaimerId"/>. Trust goes through
/// <see cref="TaleManager.ApplyPlayerInteraction"/>, i.e. ApplyPlayerTrust. Logical thread only.
/// </summary>
public class PlayerRequests
{
    private static readonly engine.Dc _dc = engine.Dc.TaleSocial;

    /// <summary>After "Not now", the same NPC does not offer the same type again for this long.</summary>
    public const float DeclineCooldownGameMinutes = 120f;

    private readonly TaleManager _manager;
    private readonly PlayerRequestRegistry _registry;

    /* (npc, type) -> declined at. Kept in memory like S1's cooldowns: a reload resets it. */
    private readonly Dictionary<(int NpcId, string Type), DateTime> _declined = new();


    public PlayerRequests(TaleManager manager, PlayerRequestRegistry registry)
    {
        _manager = manager;
        _registry = registry ?? new PlayerRequestRegistry();
    }


    public PlayerRequestRegistry Registry => _registry;


    /// <summary>What <paramref name="npcId"/> would ask the player now, or null.</summary>
    public PlayerOffer FindOffer(int npcId, DateTime now)
    {
        var npc = _manager.GetSchedule(npcId);
        if (npc == null) return null;

        // S5-e (§11.1): a take-sides ask comes before every other offer.
        var side = TakeSidesOffer(npc, now);
        if (side != null) return side;

        foreach (var def in _registry.InOrder)
        {
            if (def.IsTakeSides) continue;
            if (def.IsTrustGated && !PassesGate(npc, def.Gate)) continue;
            var offer = _offerOf(npc, def, now);
            if (offer != null) return offer;
        }
        return null;
    }


    /// <summary>
    /// S5-e (KAR-558, plan §11.1-11.2): the take-sides ask <paramref name="npc"/> would make now, or
    /// null. Its group A is at war with B, the player is Entangled and stands well with B, the NPC
    /// passes the ask's trust gate, and A has not asked today. Among the asks it can make, one per
    /// game day (<see cref="SideRules.Choose"/>).
    /// </summary>
    public PlayerOffer TakeSidesOffer(NpcSchedule npc, DateTime now)
    {
        if (npc == null || npc.GroupId < 0) return null;
        List<PlayerRequestDefinition> asks = null;
        foreach (var def in _registry.InOrder)
            if (def.IsTakeSides) (asks ??= new List<PlayerRequestDefinition>()).Add(def);
        if (asks == null) return null;

        int rival = _manager.GetRival(npc.ClusterIndex, npc.GroupId, now);
        if (rival < 0) return null;
        if (_manager.Sides.AskedToday(npc.ClusterIndex, npc.GroupId, now)) return null;
        if (!SideRules.StandsWell(_manager.GetGroupStanding(npc.ClusterIndex, rival))) return null;
        if (_manager.GetPlayerStanding(npc.ClusterIndex, now).Level < StandingLevel.Entangled) return null;

        var eligible = new List<(PlayerRequestDefinition Def, PlayerOffer Offer)>();
        foreach (var def in asks)
        {
            if (!PassesGate(npc, def.Gate)) continue;
            if (_declined.TryGetValue((npc.NpcId, def.Type), out var at)
                && now >= at && now < at.AddMinutes(DeclineCooldownGameMinutes)) continue;
            var roles = def.Need?.Roles;
            if (roles != null && roles.Count > 0
                && !roles.Exists(r => string.Equals(r, npc.Role, StringComparison.OrdinalIgnoreCase))) continue;
            var offer = _sideOfferOf(npc, def, rival, now);
            if (offer != null) eligible.Add((def, offer));
        }
        if (eligible.Count == 0) return null;

        string forced = SideOverride != null && SideOverride.TryGetValue(npc.NpcId, out var f) ? f : null;
        if (forced != null) return eligible.Find(e => e.Def.Type == forced).Offer;
        return eligible[SideRules.Choose(npc.NpcId, now, eligible.Count)].Offer;
    }


    /*
     * S5-e2 (KAR-564, plan §11.2): the offer of one take-sides ask, or null if it cannot be made. A paid
     * ask has no places; a quest ask goes from the asker (a lift) or the rival's hangout (a look at
     * their place) to the rival's hangout (the raider dropped off) or the own group's hangout, at least
     * DeliverMinDistance apart - a drive, not a step.
     */
    private PlayerOffer _sideOfferOf(NpcSchedule npc, PlayerRequestDefinition def, int rival, DateTime now)
    {
        if (string.IsNullOrEmpty(def.Quest))
            return new PlayerOffer(npc.NpcId, def.Type, null, -1, Vector3.Zero, "", -1, Vector3.Zero, "",
                RivalGroupId: rival, Amount: def.Amount);

        var model = _manager.GetSpatialModel(npc.ClusterIndex);
        if (model == null || def.Pickup == null) return null;

        // S5-e3 (KAR-565, §11.2): a member of the rival to teach a lesson - the quest follows it.
        if (def.Pickup.Location == PlayerRequestPickup.RivalMember)
        {
            var target = _manager.SideTargetOf(npc, rival);
            if (target == null) return null;
            var at = _manager.GetWorldPosition(target.NpcId, now);
            var where = target.CurrentLocationId >= 0 ? model.GetLocation(target.CurrentLocationId) : null;
            string name = target.IsKnownToPlayer ? _manager.NameOf(target) : "";
            if (string.IsNullOrEmpty(name)) name = $"their {target.Role ?? "man"}";
            string place = where != null ? PlacePhrase.Of(where, _manager.GetWorldPosition(npc.NpcId, now)) : "around";
            return new PlayerOffer(npc.NpcId, def.Type, null, -1, at, name, -1, at, place,
                RivalGroupId: rival, TargetNpcId: target.NpcId);
        }

        Location HangoutOf(int group)
        {
            int id = _manager.GetGroupHangout(npc.ClusterIndex, group);
            return id < 0 ? null : model.GetLocation(id);
        }

        int pickupId;
        Vector3 pickupPos;
        string pickupPhrase;
        if (def.Pickup.Location == PlayerRequestPickup.Requester)
        {
            pickupId = npc.IsInTransit ? -1 : npc.CurrentLocationId;
            pickupPos = _manager.GetWorldPosition(npc.NpcId, now);
            pickupPhrase = "";
        }
        else if (def.Pickup.Location == PlayerRequestPickup.RivalHangout && HangoutOf(rival) is { } theirs)
        {
            pickupId = theirs.Id;
            pickupPos = theirs.EntryPosition;
            pickupPhrase = def.Pickup.Phrase ?? "their place";
        }
        else return null;

        var deliver = def.DeliverTo switch
        {
            PlayerRequestPickup.RivalHangout => HangoutOf(rival),
            PlayerRequestPickup.OwnHangout => HangoutOf(npc.GroupId),
            _ => null
        };
        if (deliver == null || deliver.Id == pickupId) return null;
        if (_flatDistanceSq(deliver.EntryPosition, pickupPos) < def.DeliverMinDistance * def.DeliverMinDistance) return null;
        string deliverPhrase = def.DeliverTo == PlayerRequestPickup.RivalHangout ? "their place" : "our place";

        return new PlayerOffer(npc.NpcId, def.Type, null, pickupId, pickupPos, pickupPhrase,
            deliver.Id, deliver.EntryPosition, deliverPhrase, RivalGroupId: rival);
    }


    /// <summary>
    /// S5-e test override (test.tale.side): the ask an NPC makes, when it can make it, instead of the
    /// day's choice. Never saved.
    /// </summary>
    public Dictionary<int, string> SideOverride { get; } = new();


    /// <summary>
    /// S5-e: the player paid a quest-less take-sides ask (side_pay); the payment itself (cash and
    /// fund_war) is the caller's, through PlayerConversation.Pay. Applies the success outcome to the
    /// asker and the war effects (§11.4) to both groups, and stamps the group's ask for today. False if
    /// <paramref name="offer"/> is not a take-sides offer or the asker is gone.
    /// </summary>
    public bool CompleteTakeSides(PlayerOffer offer, DateTime now)
    {
        if (offer == null || !offer.IsTakeSides) return false;
        var def = _registry.Get(offer.Type);
        var npc = _manager.GetSchedule(offer.RequesterId);
        if (def == null || npc == null) return false;
        _manager.Sides.Stamp(npc.ClusterIndex, npc.GroupId, now);
        if (!_apply(offer.RequesterId, def.OnSuccess, now)) return false;
        _tookSides(npc, def, offer.RivalGroupId, now);
        return true;
    }


    /*
     * S5-e: what a fulfilled take-sides ask does beyond the favour (plan §11.4, §11.5): the war effects,
     * the secret the asker's group now holds, and the storylet the asker starts next (a raid).
     */
    private void _tookSides(NpcSchedule npc, PlayerRequestDefinition def, int rival, DateTime now)
    {
        if (rival < 0) return;     // an older save, or no rival recorded: the favour only
        _manager.ApplyWarEffects(npc.ClusterIndex, npc.GroupId, rival, def.OnSuccess, now);
        _manager.StampPlayerFact(npc, SideRules.FactSidedDay, RacketRules.DayOf(now));
        if (!string.IsNullOrEmpty(def.OnSuccess?.AskerInterrupt))
            _manager.InterruptNpc(npc.NpcId, def.OnSuccess.AskerInterrupt, now);
        Trace(_dc, $"player took npc={npc.NpcId}'s side ({def.Type}) against group {rival}");
    }


    private PlayerOffer _offerOf(NpcSchedule npc, PlayerRequestDefinition def, DateTime now)
    {
        if (_declined.TryGetValue((npc.NpcId, def.Type), out var at)
            && now >= at && now < at.AddMinutes(DeclineCooldownGameMinutes)) return null;

        // The NPC's own request in the pool: an NPC's claim wins; the player's own claim means it is taken.
        var pool = _manager.InspectPool(npc.ClusterIndex, p => _poolState(p, npc.NpcId, def.Type, now));
        if (pool.Taken) return null;

        if (pool.OpenRequestId == null && !HasNeed(npc, def, _manager.GetCurrentStorylet(npc.NpcId))) return null;

        var model = _manager.GetSpatialModel(npc.ClusterIndex);
        if (model == null || npc.HomeLocationId < 0) return null;
        var home = model.GetLocation(npc.HomeLocationId);
        if (home == null) return null;

        var p = def.Pickup;
        if (p == null) return null;
        int pickupId;
        Vector3 pickupPos;
        if (p.Location == PlayerRequestPickup.Requester)
        {
            // A lift: picked up where it stands (no location while it walks).
            pickupId = npc.IsInTransit ? -1 : npc.CurrentLocationId;
            pickupPos = _manager.GetWorldPosition(npc.NpcId, now);
        }
        else
        {
            pickupId = model.FindNearestOfType(npc.HomeLocationId, p.Location, p.ShopType);
            var pickup = pickupId < 0 ? null : model.GetLocation(pickupId);
            if (pickup == null) return null;
            pickupPos = pickup.EntryPosition;
        }

        var (deliver, deliverPhrase) = _destinationOf(npc, def, model, home, pickupPos);
        if (deliver == null) return null;

        return new PlayerOffer(npc.NpcId, def.Type, pool.OpenRequestId,
            pickupId, pickupPos, p.Phrase,
            deliver.Id, deliver.EntryPosition, deliverPhrase);
    }


    /*
     * Where the request ends. "home": the requester's home. "hangout_or_bar" (S3-d, owner
     * 2026-11-29): its group's hangout, else the nearest bar ("Drink" social venue) - in both
     * cases at least DeliverMinDistance from the pickup, so it is a drive.
     */
    private (Location Location, string Phrase) _destinationOf(NpcSchedule npc, PlayerRequestDefinition def,
        SpatialModel model, Location home, Vector3 from)
    {
        if (def.DeliverTo != "hangout_or_bar") return (home, "home");
        float minSq = def.DeliverMinDistance * def.DeliverMinDistance;

        if (npc.GroupId >= 0)
        {
            var group = _manager.GetGroup(npc.ClusterIndex, npc.GroupId);
            var hangout = group == null || group.HangoutLocationId < 0 ? null : model.GetLocation(group.HangoutLocationId);
            if (hangout != null && _flatDistanceSq(hangout.EntryPosition, from) >= minSq)
                return (hangout, "my people");
        }

        Location best = null;
        float bestSq = float.MaxValue;
        foreach (var loc in model.Locations)
        {
            if (loc.Type != "social_venue" || loc.ShopType != "Drink") continue;
            float dSq = _flatDistanceSq(loc.EntryPosition, from);
            if (dSq < minSq || dSq >= bestSq) continue;
            best = loc;
            bestSq = dSq;
        }
        return (best, "a bar");
    }


    private static float _flatDistanceSq(Vector3 a, Vector3 b)
    {
        float dx = a.X - b.X, dz = a.Z - b.Z;
        return dx * dx + dz * dz;
    }


    /// <summary>
    /// S3-d: whether the NPC trusts the player enough to ask a trust-gated favour - its own
    /// trust at least TrustMin, or its group's standing with the player at least
    /// GroupStandingMin. A gate with neither bound lets everyone through.
    /// </summary>
    public bool PassesGate(NpcSchedule npc, PlayerRequestGate gate)
    {
        if (gate == null || (!gate.TrustMin.HasValue && !gate.GroupStandingMin.HasValue)) return true;
        if (gate.TrustMin.HasValue && PlayerTrust.Knows(npc) && PlayerTrust.Get(npc) >= gate.TrustMin.Value)
            return true;
        if (gate.GroupStandingMin.HasValue && npc.GroupId >= 0
            && _manager.GetGroupStanding(npc.NpcId).Standing >= gate.GroupStandingMin.Value)
            return true;
        return false;
    }


    private readonly record struct PoolState(bool Taken, int? OpenRequestId);

    private static PoolState _poolState(InteractionPool pool, int requesterId, string type, DateTime now)
    {
        int? open = null;
        foreach (var r in pool.Requests.Values)
        {
            if (r.RequesterId != requesterId || r.Type != type || r.Timeout <= now) continue;
            if (r.ClaimerId.HasValue) return new PoolState(true, null);
            open ??= r.Id;
        }
        return new PoolState(false, open);
    }


    /// <summary>
    /// The NPC has the need behind <paramref name="def"/>: its role is listed, its properties are
    /// within bounds, and it is not in a storylet that already meets the need (eating).
    /// </summary>
    public static bool HasNeed(NpcSchedule npc, PlayerRequestDefinition def, StoryletDefinition current)
    {
        var need = def.Need;
        if (need == null) return false;
        if (need.InTransit && !npc.IsInTransit) return false;
        if (need.Desperation != null && npc.Properties != null
            && !need.Desperation.Contains(StoryletSelector.ComputeDesperation(npc))) return false;
        if (need.Roles != null && need.Roles.Count > 0
            && !need.Roles.Exists(r => string.Equals(r, npc.Role, StringComparison.OrdinalIgnoreCase))) return false;
        if (need.Properties == null) return true;
        foreach (var (key, bound) in need.Properties)
        {
            float v = npc.Properties != null && npc.Properties.TryGetValue(key, out var x) ? x : 0.5f;
            if (!bound.Contains(v)) return false;
            if (bound.Min.HasValue && Lowers(current, key, v)) return false;
        }
        return true;
    }


    /// <summary>
    /// Whether the storylet's postconditions lower <paramref name="property"/> from
    /// <paramref name="current"/>: a negative delta, or an assignment below it
    /// (parsed as StoryletSelector.ApplyPostconditions does).
    /// </summary>
    public static bool Lowers(StoryletDefinition storylet, string property, float current)
    {
        if (storylet?.Postconditions == null || !storylet.Postconditions.TryGetValue(property, out var expr)
            || string.IsNullOrEmpty(expr)) return false;
        if (expr.StartsWith("="))
            return float.TryParse(expr.AsSpan(1), NumberStyles.Float, CultureInfo.InvariantCulture, out var set)
                   && set < current;
        return float.TryParse(expr, NumberStyles.Float, CultureInfo.InvariantCulture, out var delta) && delta < 0f;
    }


    /// <summary>
    /// The player said yes. Claims the NPC's open request for the player, or emits one claimed by
    /// the player; marks the requester as known so its schedule survives depopulation.
    /// Null if the offer no longer holds.
    /// </summary>
    public PlayerRequest Accept(int npcId, string type, DateTime now)
    {
        var npc = _manager.GetSchedule(npcId);
        var def = _registry.Get(type);
        if (npc == null || def == null) return null;
        // S5-e: the quest-less ask is paid, not accepted (tale.side.pay).
        if (def.IsTakeSides) return string.IsNullOrEmpty(def.Quest) ? null : _acceptTakeSides(npc, def, now);
        if (def.IsTrustGated && !PassesGate(npc, def.Gate)) return null;
        var offer = _offerOf(npc, def, now);
        if (offer == null) return null;

        DateTime deadline = now.AddMinutes(def.DeadlineGameMinutes);
        int? poolId = _manager.InspectPool(npc.ClusterIndex, pool =>
        {
            int id = offer.PoolRequestId
                     ?? pool.EmitRequest(npc.NpcId, type, offer.DeliverLocationId, 0.5f, deadline, "player", now);
            return pool.ClaimRequest(id, InteractionPool.PlayerClaimerId) ? id : (int?)null;
        });

        _manager.MarkPlayerContact(npc);
        Trace(_dc, $"player accepted {type} from npc={npcId}, pool request {poolId?.ToString() ?? "none"}, "
                   + $"pickup {offer.PickupLocationId}, deliver {offer.DeliverLocationId}, deadline {deadline:HH:mm}");
        return new PlayerRequest(type, npcId, npc.ClusterIndex, poolId,
            offer.PickupLocationId, offer.PickupPosition, offer.DeliverLocationId, offer.DeliverPosition,
            now, deadline);
    }


    /*
     * S5-e2: the player said yes to a take-sides quest ask - the offer the dialogue showed, still
     * holding. No pool request (no NPC can fulfil one); the group has asked for today; the rival is
     * fixed now and saved with the quest (§11.3).
     */
    private PlayerRequest _acceptTakeSides(NpcSchedule npc, PlayerRequestDefinition def, DateTime now)
    {
        var offer = TakeSidesOffer(npc, now);
        if (offer == null || offer.Type != def.Type) return null;
        _manager.Sides.Stamp(npc.ClusterIndex, npc.GroupId, now);
        _manager.MarkPlayerContact(npc);
        DateTime deadline = now.AddMinutes(def.DeadlineGameMinutes);
        Trace(_dc, $"player accepted {def.Type} from npc={npc.NpcId} against group {offer.RivalGroupId}, "
                   + $"pickup {offer.PickupLocationId}, deliver {offer.DeliverLocationId}, deadline {deadline:HH:mm}");
        return new PlayerRequest(def.Type, npc.NpcId, npc.ClusterIndex, null,
            offer.PickupLocationId, offer.PickupPosition, offer.DeliverLocationId, offer.DeliverPosition,
            now, deadline, offer.RivalGroupId, offer.TargetNpcId);
    }


    /// <summary>
    /// KAR-514: what fulfilling the offer would bring the player, for the dialogue - the
    /// requester's trust gain as it would be applied now (repeat scale and flattening
    /// included, nothing applied), its group if it has one (S1-e: the group's standing moves
    /// with it, S2: its circle hears of it), and a favour owed. S3 pays no money (D5).
    /// E.g. "(+0.34 trust · the Rusted Syndicate will hear of it · a favour owed)".
    /// </summary>
    public string BenefitOf(PlayerOffer offer, DateTime now)
    {
        var def = offer == null ? null : _registry.Get(offer.Type);
        if (def?.OnSuccess == null) return "";
        var npc = _manager.GetSchedule(offer.RequesterId);
        if (npc == null) return "";

        var parts = new List<string>();
        // S5-e: a paid ask's trust comes from the payment (fund_war), not from its success outcome.
        string interaction = def.OnSuccess.Interaction ?? (def.Amount > 0 ? SideRules.PayInteraction : null);
        if (!string.IsNullOrEmpty(interaction))
        {
            float delta = _manager.PlayerInteractions.PreviewTrustDelta(offer.RequesterId, interaction, now);
            if (delta > 0.005f) parts.Add(string.Create(CultureInfo.InvariantCulture, $"+{delta:0.00} trust"));
        }
        if (npc.GroupId >= 0)
        {
            var group = _manager.GetGroup(npc.ClusterIndex, npc.GroupId);
            if (!string.IsNullOrEmpty(group?.Name)) parts.Add($"the {group.Name} will hear of it");
        }
        if (def.OnSuccess.Favour) parts.Add("a favour owed");
        return parts.Count == 0 ? "" : "(" + string.Join(" · ", parts) + ")";
    }


    /// <summary>
    /// "Not now": the NPC does not ask again for a while. A low-stakes request changes nothing
    /// else; refusing a trust-gated one applies its decline outcome (refused_me) and is
    /// remembered as a refused favour (trust only, not a favour direction).
    /// </summary>
    public void Decline(int npcId, string type, DateTime now)
    {
        _declined[(npcId, type)] = now;
        var def = _registry.Get(type);
        if (def?.OnDecline != null) _apply(npcId, def.OnDecline, now);
        // S5-e: a refused take-sides ask closes the group's asking for today; B never learns of it.
        if (def != null && def.IsTakeSides && _manager.GetSchedule(npcId) is { GroupId: >= 0 } asker)
            _manager.Sides.Stamp(asker.ClusterIndex, asker.GroupId, now);
        if (def != null && def.IsGated && _manager.GetSchedule(npcId) is { } npc)
        {
            PlayerFavours.Add(npc, PlayerFavours.Refused);
            _manager.MarkPlayerContact(npc);
        }
    }


    /// <summary>
    /// Delivered: the success outcome on the requester (help, its properties, the favour), and the
    /// request's signal if its pool entry still exists. Works on a kept schedule whose cluster is
    /// not populated. False if the requester's schedule is gone.
    /// </summary>
    public bool Complete(PlayerRequest request, DateTime now)
    {
        var def = _registry.Get(request.Type);
        if (!_apply(request.RequesterId, def?.OnSuccess, now)) return false;
        if (def is { IsTakeSides: true } && _manager.GetSchedule(request.RequesterId) is { } asker)
            _tookSides(asker, def, request.RivalGroupId, now);
        _manager.InspectPool(request.ClusterIndex, pool =>
        {
            if (request.PoolRequestId is int id && pool.Requests.TryGetValue(id, out var r)
                && r.RequesterId == request.RequesterId && r.Type == request.Type
                && r.ClaimerId == InteractionPool.PlayerClaimerId)
                pool.EmitSignal(id, "request_fulfilled", InteractionPool.PlayerClaimerId, now);
            return 0;
        });
        Trace(_dc, $"player fulfilled {request.Type} for npc={request.RequesterId}");
        return true;
    }


    /// <summary>
    /// S5-e3 (KAR-565, §11.6): the quest could not go on through nobody's fault (a fight's target whose
    /// schedule is gone): no outcome at all, neither favour nor let-down.
    /// </summary>
    public void Lapse(PlayerRequest request)
    {
        Trace(_dc, $"player request {request.Type} for npc={request.RequesterId} lapsed (target {request.TargetNpcId} gone)");
    }


    /// <summary>Deadline passed or given up: the fail outcome, no favour.</summary>
    public bool Fail(PlayerRequest request, DateTime now)
    {
        var def = _registry.Get(request.Type);
        bool ok = _apply(request.RequesterId, def?.OnFail, now);
        Trace(_dc, $"player failed {request.Type} for npc={request.RequesterId}");
        return ok;
    }


    private bool _apply(int npcId, PlayerRequestOutcome outcome, DateTime now)
    {
        var npc = _manager.GetSchedule(npcId);
        if (npc == null)
        {
            Warning(_dc, $"Player request outcome for npc={npcId}, which has no schedule; nothing changed.");
            return false;
        }
        if (outcome == null) return true;
        if (!string.IsNullOrEmpty(outcome.Interaction))
            _manager.ApplyPlayerInteraction(npcId, outcome.Interaction, now);
        if (outcome.RequesterProperties != null)
        {
            npc.Properties ??= new Dictionary<string, float>();
            foreach (var (key, delta) in outcome.RequesterProperties)
            {
                float v = npc.Properties.TryGetValue(key, out var x) ? x : 0.5f;
                npc.Properties[key] = Math.Clamp(v + delta, 0f, 1f);
            }
        }
        if (outcome.Favour) PlayerFavours.Add(npc, PlayerFavours.Done);
        _manager.MarkPlayerContact(npc);
        return true;
    }
}
