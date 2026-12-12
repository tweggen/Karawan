using System.Collections.Generic;
using System.Numerics;
using DefaultEcs;
using engine;
using engine.draw.components;
using engine.joyce;
using engine.tale;
using engine.tale.components;
using static engine.Logger;

namespace nogame.modules.debugger;

/**
 * Per-NPC TALE debug overlay (TALE S0 W7, KAR-449).
 *
 * While the property debug.tale.overlay is true, every materialised TALE NPC
 * carries a child label entity with an OSDText showing role, storylet, tier,
 * group and Trust[-1] (see engine.tale.TaleOverlayText). While it is false,
 * no label entity exists.
 *
 * Refreshed at most twice a second on the logical thread. The module keeps its
 * own npcId -> label map: the real death paths dispose NPC entities without
 * walking their children (only HierarchyApi.Delete is recursive), so a label
 * whose NPC is gone would otherwise stay behind.
 */
public class TaleOverlayModule : AModule
{
    private static readonly engine.Dc _dc = engine.Dc.TaleManager;

    public const string PropName = "debug.tale.overlay";

    public float RefreshInterval { get; set; } = 0.5f;
    public float MaxDistance { get; set; } = 40f;
    public Vector3 LabelOffset { get; set; } = new(0f, 2.2f, 0f);

    private const uint TextColor = 0xffeeee22;
    private const uint FontSize = 12;

    /* Built on first use: the properties above may be set after construction. */
    private nogame.tools.NpcLabels _labelsBuilt;
    private nogame.tools.NpcLabels _labels => _labelsBuilt ??= new nogame.tools.NpcLabels
    {
        EntityName = "nogame.debugger.taleOverlay", Offset = LabelOffset, MaxDistance = MaxDistance,
        FontSize = FontSize
    };

    private float _sinceRefresh = 0f;


    private void _refresh()
    {
        bool isOn = (bool)engine.Props.Get(PropName, false);
        var taleManager = I.TryGet<TaleManager>();
        if (!isOn || null == taleManager)
        {
            _labels.Clear();
            return;
        }

        // S5-a/b (KAR-554, KAR-555): each NPC's opportunity line - S: surfaced by the budget, L: latent.
        var surfacing = taleManager.Surfacing.Current;
        var wanted = new Dictionary<int, (Entity, string, uint)>();
        foreach (var (npcId, eNpc) in nogame.tools.NpcLabels.MaterialisedNpcs(_engine))
        {
            if (!eNpc.IsAlive || wanted.ContainsKey(npcId)) continue;
            var schedule = taleManager.GetSchedule(npcId);
            if (null == schedule) continue;
            try
            {
                var own = schedule.GroupId >= 0 ? taleManager.GroupView.Get(schedule.ClusterIndex, schedule.GroupId) : null;
                var rival = own != null && own.TopRivalId >= 0 ? taleManager.GetGroup(schedule.ClusterIndex, own.TopRivalId) : null;
                // S5-d: the NPC's generated name on top (dev only; there is no name tag in play).
                string name = taleManager.NameOf(schedule);
                wanted[npcId] = (eNpc, (name.Length > 0 ? name + "\n" : "") + TaleOverlayText.Format(schedule,
                    taleManager.GetGroup(schedule.ClusterIndex, schedule.GroupId),
                    taleManager.IsTier2(npcId), rival, own?.TensionMax ?? 0f,
                    surfacing.KindsOf(npcId, true) ?? surfacing.KindsOf(npcId, false),
                    surfacing.KindsOf(npcId, true) != null), TextColor);
            }
            catch (System.InvalidOperationException)
            {
                /* A worker thread changed Trust while we read it. A debug view; next refresh. */
            }
        }
        _labels.Sync(_engine, wanted);
    }


    private void _onLogicalFrame(object? sender, float dt)
    {
        _sinceRefresh += dt;
        if (_sinceRefresh < RefreshInterval) return;
        _sinceRefresh = 0f;
        _refresh();
    }


    protected override void OnModuleDeactivate()
    {
        _engine.OnLogicalFrame -= _onLogicalFrame;
        _labels.Clear();
    }


    protected override void OnModuleActivate()
    {
        _sinceRefresh = RefreshInterval;
        _engine.OnLogicalFrame += _onLogicalFrame;
    }
}
