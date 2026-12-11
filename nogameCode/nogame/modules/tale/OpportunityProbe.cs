using System;
using System.Collections.Generic;
using System.Numerics;
using engine;
using engine.tale;

namespace nogame.modules.tale;


/**
 * TALE S5-a (KAR-554; docs/tale/plans/proposed/TALE-S5-SURFACING.md §3.1, §3.6, §7): the opportunity
 * scan around the player, as the game sees it - over the materialised NPCs (where their entities
 * stand), or over the NPCs their schedules put on the street (what the Perf test counts). The debug
 * pane, the overlay, the hourly metrics line and test.tale.opportunities all read it here, so they
 * cannot disagree. Logical thread.
 */
public static class OpportunityProbe
{
    /** The scan around the player now; Empty without TALE, a game state or a clock. */
    public static OpportunityReading NearPlayer(Engine engine, bool bySchedule, float radius = OpportunityScan.Radius)
    {
        var tm = I.TryGet<TaleManager>();
        var gameState = TaleNarrationBindings.TryGetGameState();
        if (tm == null || gameState == null) return OpportunityReading.Empty;
        DateTime now;
        try { now = I.Get<nogame.modules.daynite.Controller>().GameNow; }
        catch { return OpportunityReading.Empty; }
        if (now.Year < nogame.GameState.GameT0.Year) return OpportunityReading.Empty;

        var player = gameState.PlayerPosition;
        var npcs = bySchedule ? _bySchedule(tm, now) : _materialised(engine);
        return tm.ScanOpportunities(player, now, npcs, gameState.Cash >= RacketRules.Fee,
            TaleNarrationBindings.PlayerHasRequestQuest(), radius);
    }


    /**
     * TALE S5-b (KAR-555): bring the surfacing budget up to date around the player - a scan of the
     * materialised NPCs out to SurfacingBudget.KeepRadius, at the player's standing level in
     * <paramref name="clusterIndex"/> (Anonymous when unknown). TaleModule calls it once a second;
     * the markers, the overlay and the pane read TaleManager.Surfacing.Current.
     */
    public static SurfacingReading UpdateSurfacing(Engine engine, int clusterIndex)
    {
        var tm = I.TryGet<TaleManager>();
        if (tm == null) return SurfacingReading.Empty;
        var scan = NearPlayer(engine, bySchedule: false, SurfacingBudget.KeepRadius);
        DateTime now;
        try { now = I.Get<nogame.modules.daynite.Controller>().GameNow; }
        catch { now = default; }
        var level = clusterIndex >= 0 && tm.IsClusterPopulated(clusterIndex)
            ? tm.GetPlayerStanding(clusterIndex, now).Level
            : tm.StandingOverride ?? StandingLevel.Anonymous;
        return tm.UpdateSurfacing(scan, level, TaleNarrationBindings.PlayerHasRequestQuest());
    }


    private static List<OpportunityNpc> _materialised(Engine engine)
    {
        var result = new List<OpportunityNpc>();
        foreach (var e in engine.GetEcsWorld().GetEntities()
                     .With<engine.tale.components.TaleNpcId>()
                     .With<engine.joyce.components.Transform3ToWorld>().AsEnumerable())
        {
            result.Add(new OpportunityNpc(e.Get<engine.tale.components.TaleNpcId>().NpcId,
                e.Get<engine.joyce.components.Transform3ToWorld>().Matrix.Translation));
        }
        return result;
    }


    private static List<OpportunityNpc> _bySchedule(TaleManager tm, DateTime now)
    {
        var result = new List<OpportunityNpc>();
        foreach (int clusterIndex in tm.GetPopulatedClusters())
            result.AddRange(tm.StreetNpcsBySchedule(clusterIndex, now));
        return result;
    }
}
