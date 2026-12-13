using System.Globalization;
using System.Linq;
using engine;
using engine.tale;
using ImGuiNET;

namespace joyce.ui;

/**
 * The TALE pane (TALE S0 W8): one cluster's society and the selected NPC.
 *
 * ImGui renders on the render thread, so this reads only the snapshot that
 * TaleModule copies once a second while the editor is open
 * (TaleDebugState.Latest), and talks back only through TaleDebugState's
 * request fields.
 */
public class Tale : APart
{
    private const string OverlayProp = "debug.tale.overlay";

    private readonly EntityState _entityState;
    private int _typedNpcId = -1;


    private static string _f(double? v) =>
        v.HasValue ? v.Value.ToString("F2", CultureInfo.InvariantCulture) : "-";


    private static void _requestNpc(TaleDebugState state, int npcId)
    {
        state.RequestedNpcId = npcId;
    }


    private void _renderHeader(TaleDebugState state, TaleDebugSnapshot snap)
    {
        string current = snap.ClusterIndex < 0 ? "(none populated)"
            : $"cluster {snap.ClusterIndex}{(snap.IsPlayersCluster ? " (player's)" : "")}";
        if (ImGui.BeginCombo("Cluster", current))
        {
            if (ImGui.Selectable("player's cluster", state.RequestedClusterIndex < 0))
                state.RequestedClusterIndex = -1;
            foreach (int index in snap.PopulatedClusters)
            {
                if (ImGui.Selectable($"cluster {index}", state.RequestedClusterIndex == index))
                    state.RequestedClusterIndex = index;
            }
            ImGui.EndCombo();
        }

        ImGui.Text($"Game time {snap.GameNow:yyyy-MM-dd HH:mm}");
        ImGui.Text($"{snap.NpcCount} NPCs: {snap.Materialized} materialised, {snap.Tier2} tier 2, " +
                   $"{snap.InTransit} in transit, {snap.KnownToPlayer} known to the player");
        if (snap.Hearsay is { } hs)
            ImGui.Text($"Heard of the player: {hs.Holders} NPCs ({hs.Share:P0}), " +
                       $"first-hand {hs.KnowFirstHand}" +
                       (hs.ByGeneration.Count > 0
                           ? "; " + string.Join(", ", hs.ByGeneration.Select(kv => $"gen {kv.Key}: {kv.Value}"))
                           : ""));
        if (snap.RoleCounts is { Count: > 0 } roles)
            ImGui.TextWrapped("Roles: " + string.Join(", ", roles.Select(kv => $"{kv.Key} {kv.Value}")));
        _renderOpportunities(snap);

        bool overlay = (bool)Props.Get(OverlayProp, false);
        if (ImGui.Checkbox("Overlay above NPCs (debug.tale.overlay)", ref overlay))
        {
            bool value = overlay;
            _engine.QueueMainThreadAction(() => Props.Set(OverlayProp, value));
        }
    }


    private static string _counts(OpportunityReading r) =>
        $"{r.Items.Count} (request {r.Count(OpportunityKind.Request)}, approach {r.Count(OpportunityKind.Approach)}, " +
        $"situation {r.Count(OpportunityKind.Situation)}, hook {r.Count(OpportunityKind.Hook)}) on {r.NpcsNear} NPCs";


    /*
     * TALE S5-a/b (KAR-554, KAR-555; plan §3.6): what the player could act on within 100 m, what the
     * budget surfaced of it and what stays latent, around the entities and by schedule.
     */
    private void _renderOpportunities(TaleDebugSnapshot snap)
    {
        var seen = snap.Opportunities;
        if (seen == null)
        {
            ImGui.Text("Opportunities near the player: (no scan)");
            return;
        }
        var surfacing = snap.Surfacing ?? SurfacingReading.Empty;
        ImGui.Text($"Opportunities within {seen.Radius:F0} m: surfaced {surfacing.Surfaced.Count} / latent " +
                   $"{surfacing.Latent.Count} at {PlayerStandingLevel.Name(surfacing.Level)} - {_counts(seen)}");
        if (snap.OpportunitiesBySchedule is { } bySchedule)
            ImGui.Text($"  by schedule (street NPCs): {_counts(bySchedule)}");
        int n = surfacing.Surfaced.Count + surfacing.Latent.Count;
        if (n == 0 || !ImGui.TreeNode($"Opportunities ({n})###opportunities")) return;
        foreach (var o in surfacing.Surfaced)
            ImGui.Text($"S {o.Kind.ToString().ToLowerInvariant()} @ {o.Distance:F0} m: {o.Source}");
        foreach (var o in surfacing.Latent)
            ImGui.Text($"L {o.Kind.ToString().ToLowerInvariant()} @ {o.Distance:F0} m: {o.Source}");
        ImGui.TreePop();
    }


    private void _renderMetrics(TaleDebugSnapshot snap)
    {
        if (!ImGui.TreeNode("Metrics")) return;
        var m = snap.Metrics;
        string types = string.Join(", ", m.GroupCountByType.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key} {kv.Value}"));
        ImGui.Text($"Groups {m.GroupCount} ({types})");
        ImGui.Text($"Size min/median/max {m.GroupSizeMin}/{_f(m.GroupSizeMedian)}/{m.GroupSizeMax}, " +
                   $"in groups {m.NpcsInGroups} ({_f(m.GroupMembershipRatio)}), mismatch {m.GroupTableMismatch}");
        ImGui.Text($"Pairs {m.KnownPairs}, density {_f(m.TrustDensity)}, strong {m.StrongPairs}");
        ImGui.Text($"Trust intra {_f(m.MeanIntraGroupTrust)}, inter {_f(m.MeanInterGroupTrust)}");
        ImGui.Text($"Met the player {m.MetPlayer} ({_f(m.MetPlayerShare)}), mean trust {_f(m.MeanPlayerTrust)}");
        ImGui.Text($"Group relations: rivals {m.RivalPairs}, allies {m.AlliedPairs}, mean tension {_f(m.MeanTension)}");
        if (snap.StandingLevel is { } level)
        {
            var i = level.Inputs;
            ImGui.Text($"Player standing: {level.Name} (known {i.KnownEnter}/{i.KnownStay}, " +
                       $"groups {i.GroupsEnter}/{i.GroupsStay}, favours {i.FavourDirections}, rivals {i.RivalGroups})");
        }
        if (m.Bake != null)
            ImGui.Text($"Bake {m.Bake.Category}/{m.Bake.Index}: match {_f(m.Bake.MatchRatio)}, " +
                       $"coverage {_f(m.Bake.Coverage)}");
        ImGui.Text($"Churn/day {_f(m.MembershipChurnPerDay)} over {m.HistoryDays} days, " +
                   $"+{_f(m.GroupsCreatedPerDay)}/-{_f(m.GroupsDissolvedPerDay)} groups/day");

        var churn = snap.ChurnPerDay.ToArray();
        if (churn.Length > 0)
            ImGui.PlotLines("Membership changes/day", ref churn[0], churn.Length);
        ImGui.TreePop();
    }


    private void _renderGroups(TaleDebugState state, TaleDebugSnapshot snap)
    {
        if (!ImGui.TreeNode($"Groups ({snap.Groups.Count})###groups")) return;
        foreach (var g in snap.Groups)
        {
            string hangout = g.HangoutLocationId < 0 ? "no hangout"
                : $"hangout {g.HangoutLocationId}" + (g.HangoutDistance.HasValue ? $" @ {g.HangoutDistance.Value:F0} m" : "");
            string label = $"g{g.GroupId} {g.Name} [{g.Type}] x{g.MemberIds.Count}, {hangout}, " +
                           $"player {_f(g.MeanPlayerTrust)} ({g.MembersWhoMetPlayer} met), standing {g.Standing:+0.00;-0.00;0}###g{g.GroupId}";
            if (ImGui.TreeNode(label))
            {
                foreach (int id in g.MemberIds)
                {
                    if (ImGui.Selectable($"NPC {id}", state.RequestedNpcId == id))
                        _requestNpc(state, id);
                }
                ImGui.TreePop();
            }
        }
        ImGui.TreePop();
    }


    /* TALE S4-e: who is at odds with whom, highest tension first. */
    private void _renderRelations(TaleDebugSnapshot snap)
    {
        var rel = snap.Relations;
        if (rel == null || rel.Count == 0 || !ImGui.TreeNode($"Group relations ({rel.Count})###relations")) return;
        foreach (var r in rel)
        {
            string state = r.Tension >= GroupAggregate.RivalTension ? " RIVALS"
                : r.Affinity >= GroupRelations.AlliedAffinity && r.Tension < GroupRelations.AlliedMaxTension ? " allies" : "";
            ImGui.Text($"g{r.GroupA} {r.NameA} x g{r.GroupB} {r.NameB}: tension {r.Tension:F2}, affinity {r.Affinity:F2}{state}");
        }
        ImGui.TreePop();
    }


    private void _renderMatrix(TaleDebugSnapshot snap)
    {
        if (snap.MatrixGroupIds.Count < 2 || !ImGui.TreeNode("Inter-group trust")) return;
        int n = snap.MatrixGroupIds.Count;
        if (ImGui.BeginTable("tale_matrix", n + 1, ImGuiTableFlags.Borders | ImGuiTableFlags.SizingFixedFit))
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            foreach (int id in snap.MatrixGroupIds)
            {
                ImGui.TableNextColumn();
                ImGui.Text($"g{id}");
            }
            for (int i = 0; i < n; i++)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.Text($"g{snap.MatrixGroupIds[i]}");
                for (int j = 0; j < n; j++)
                {
                    ImGui.TableNextColumn();
                    ImGui.Text(_f(snap.InterGroupMatrix[i][j]));
                }
            }
            ImGui.EndTable();
        }
        ImGui.TreePop();
    }


    /*
     * TALE S2b-e: the cluster's open requests and the NPCs with an interrupt pending or a
     * storylet paused. Selecting one shows it below.
     */
    private void _renderRequests(TaleDebugState state, TaleDebugSnapshot snap)
    {
        var requests = snap.OpenRequests ?? System.Array.Empty<TaleDebugRequest>();
        if (ImGui.TreeNode($"Open requests ({requests.Count})###requests"))
        {
            foreach (var r in requests)
            {
                // TALE S3-e: -1 unclaimed, -2 (InteractionPool.PlayerClaimerId) taken by the player.
                string claim = r.ClaimerId >= 0 ? $"claimed by {r.ClaimerId}"
                    : r.ClaimerId == global::engine.tale.InteractionPool.PlayerClaimerId ? "taken by the player"
                    : "unclaimed";
                if (ImGui.Selectable($"#{r.Id} {r.Type} from NPC {r.RequesterId} ({r.StoryletContext}) at {r.LocationId}, " +
                                     $"{r.EmittedAt:HH:mm}-{r.Timeout:HH:mm}, {claim}###r{r.Id}",
                        state.RequestedNpcId == r.RequesterId))
                    _requestNpc(state, r.ClaimerId >= 0 ? r.ClaimerId : r.RequesterId);
            }
            ImGui.TreePop();
        }

        var interruptions = snap.Interruptions ?? System.Array.Empty<TaleDebugInterruption>();
        if (ImGui.TreeNode($"Interruptions ({interruptions.Count} NPCs)###interruptions"))
        {
            foreach (var i in interruptions)
            {
                string pending = i.PendingInterrupt != null ? $"pending {i.PendingInterrupt}" : "running";
                if (ImGui.Selectable($"NPC {i.NpcId} {i.Role}: {i.CurrentStorylet}, {pending}, " +
                                     $"{i.PausedCount} paused###i{i.NpcId}", state.RequestedNpcId == i.NpcId))
                    _requestNpc(state, i.NpcId);
            }
            ImGui.TreePop();
        }

        // TALE S5-e1b: who holds a secret of the player's, and how long it can still leak.
        // S6-a (KAR-566): the cities the player has left, and the last return.
        if (snap.LastAwayDecay is { } back)
            ImGui.Text($"Last return: cluster {back.ClusterIndex} after {back.AwayDays:0.0} d, " +
                       $"x{back.Factor:0.00}, {back.Npcs} NPCs");
        var away = snap.Away ?? System.Array.Empty<TaleDebugAway>();
        if (away.Count > 0 && ImGui.TreeNode($"Away from ({away.Count})###away"))
        {
            foreach (var a in away)
                ImGui.Text($"cluster {a.ClusterIndex}: left {a.LeftAt:MM-dd HH:mm}, away {a.AwayDays:0.0} d, " +
                           $"would decay x{a.WouldDecay:0.00}, {a.KnownNpcs} know the player");
            ImGui.TreePop();
        }

        var secrets = snap.Secrets ?? System.Array.Empty<TaleDebugSecret>();
        if (secrets.Count > 0 && ImGui.TreeNode($"Secrets ({secrets.Count})###secrets"))
        {
            foreach (var x in secrets)
            {
                if (ImGui.Selectable($"NPC {x.NpcId} {x.Role}, g{x.GroupId}: {x.DaysLeft:F1} days left###x{x.NpcId}",
                        state.RequestedNpcId == x.NpcId))
                    _requestNpc(state, x.NpcId);
            }
            ImGui.TreePop();
        }
    }


    private void _renderStanding(TaleDebugState state, TaleDebugSnapshot snap)
    {
        if (!ImGui.TreeNode($"Player standing ({snap.PlayerStanding.Count} NPCs)###standing")) return;
        foreach (var s in snap.PlayerStanding)
        {
            string group = s.GroupId >= 0 ? $"g{s.GroupId}" : "no group";
            if (ImGui.Selectable($"NPC {s.NpcId} {s.Role}, {group}: {_f(s.Trust)}###s{s.NpcId}",
                    state.RequestedNpcId == s.NpcId))
                _requestNpc(state, s.NpcId);
        }
        ImGui.TreePop();
    }


    private void _renderSelected(TaleDebugState state, TaleDebugSnapshot snap)
    {
        ImGui.Separator();
        if (ImGui.InputInt("NPC id (-1: inspector's)", ref _typedNpcId))
            _requestNpc(state, _typedNpcId < 0 ? -1 : _typedNpcId);
        if (state.RequestedNpcId >= 0)
        {
            ImGui.SameLine();
            if (ImGui.Button("Follow inspector"))
            {
                _typedNpcId = -1;
                _requestNpc(state, -1);
            }
        }

        var npc = snap.Selected;
        if (npc == null)
        {
            ImGui.Text("No TALE NPC selected.");
            return;
        }

        ImGui.Text($"NPC {npc.NpcId} (cluster {npc.ClusterIndex}), {npc.Role}" +
                   (string.IsNullOrEmpty(npc.Name) ? "" : $", {npc.Name}"));
        ImGui.Text($"Storylet {npc.CurrentStorylet} {npc.CurrentStart:HH:mm}-{npc.CurrentEnd:HH:mm}" +
                   (npc.NextForcedStorylet != null ? $", next forced {npc.NextForcedStorylet}" : ""));
        if (npc.Hearsay is { } heard)
            ImGui.Text($"Heard of the player: regard {_f(heard.Regard)}, weight {_f(heard.Weight)}, " +
                       $"gen {heard.Generation}, since {heard.HeardAt:MM-dd HH:mm}" +
                       (heard.Facts.Count > 0 ? $" ({string.Join(", ", heard.Facts)})" : ""));
        if (npc.PendingInterrupt != null)
            ImGui.Text($"Interrupt pending: {npc.PendingInterrupt} ({npc.PendingInterruptScope}) since {npc.PendingInterruptAt:HH:mm}");
        if (npc.PausedStorylets is { Count: > 0 } paused)
            ImGui.Text($"Paused: {string.Join(" < ", paused)}");
        ImGui.Text($"At {npc.CurrentLocationId} ({npc.CurrentLocationType ?? "?"})" +
                   (npc.IsInTransit ? $", in transit to {npc.TransitToLocationId}" : "") +
                   $"; home {npc.HomeLocationId}, work {npc.WorkplaceLocationId}");
        ImGui.Text(npc.GroupId >= 0 ? $"Group g{npc.GroupId} {npc.GroupName} [{npc.GroupType}]" : "No group");
        ImGui.Text($"Trust in the player {_f(npc.PlayerTrust)}");
        ImGui.Text($"Flags: {(npc.IsMaterialized ? "materialised" : "abstract")}" +
                   (npc.IsTier2 ? ", tier 2" : "") +
                   (npc.HasPlayerDeviation ? ", deviated" : "") +
                   (npc.IsKnownToPlayer ? ", known to the player" : ""));

        if (ImGui.TreeNode($"Properties ({npc.Properties.Count})###props"))
        {
            foreach (var (key, value) in npc.Properties)
                ImGui.Text($"{key} = {_f(value)}");
            ImGui.TreePop();
        }

        if (ImGui.TreeNode($"Strongest trust ({npc.StrongestTrust.Count})###trust"))
        {
            foreach (var (otherId, value) in npc.StrongestTrust)
            {
                if (ImGui.Selectable($"NPC {otherId}: {_f(value)}###t{otherId}"))
                    _requestNpc(state, otherId);
            }
            ImGui.TreePop();
        }
    }


    public override void Render(float dt)
    {
        var state = I.TryGet<TaleDebugState>();
        if (I.TryGet<TaleManager>() == null || state == null)
        {
            ImGui.Text("(TALE not active)");
            return;
        }

        state.SelectedEntity = _entityState.CurrentEntity;

        var snap = state.Latest;
        if (snap == null)
        {
            ImGui.Text("Waiting for the first snapshot...");
            return;
        }

        _renderHeader(state, snap);
        _renderMetrics(snap);
        _renderGroups(state, snap);
        _renderRelations(snap);
        _renderMatrix(snap);
        _renderRequests(state, snap);
        _renderStanding(state, snap);
        _renderSelected(state, snap);
    }


    public Tale(Main uiMain, EntityState entityState) : base(uiMain)
    {
        _entityState = entityState;
    }
}
