using System.Collections.Generic;
using DefaultEcs;
using engine;
using engine.tale;

namespace nogame.modules.tale;

/**
 * KAR-515: a small marker over a materialised NPC who would ask the player for something right
 * now - the same TaleManager.FindPlayerOffer the conversation asks when it opens (TALE S3), so a
 * marked NPC is one that asks. Since S5-b (KAR-555) only the requests the surfacing budget chose
 * (TaleManager.Surfacing, at most three within 100 m) are marked; the others are latent and still
 * ask when talked to (owner D2). Amber for a low-stakes request (food, a lift home),
 * red for someone in trouble (the trust-gated lift). Hidden while a request quest runs, since
 * then nobody asks (S3 D4).
 *
 * On while the property nogame.tale.requestMarkers is true (the default). Refreshed about once
 * a second on the logical thread; an offer depends on hunger, fatigue and where the NPC is,
 * which change over game minutes, not frames.
 */
public class RequestMarkerModule : AModule
{
    public const string PropName = "nogame.tale.requestMarkers";
    public const string Marker = "!";

    public float RefreshInterval { get; set; } = 1f;

    private const uint LowStakesColor = 0xffffaa22;   // amber (ARGB, as the OSD's other colours)
    private const uint TrustGatedColor = 0xffff4433;  // red

    private nogame.tools.NpcLabels _labelsBuilt;
    private nogame.tools.NpcLabels _labels => _labelsBuilt ??= new nogame.tools.NpcLabels
    {
        EntityName = "nogame.tale.requestMarker",
        Offset = new System.Numerics.Vector3(0f, 2.4f, 0f),
        MaxDistance = 40f,
        FontSize = 20,
        Size = new System.Numerics.Vector2(40f, 30f)
    };

    private float _sinceRefresh;


    /** The marker colour for an offer of this request type; trust-gated requests stand out. */
    public static uint ColorOf(PlayerRequestDefinition def) =>
        def != null && def.IsTrustGated ? TrustGatedColor : LowStakesColor;


    private void _refresh()
    {
        var taleManager = I.TryGet<TaleManager>();
        if (!(bool)engine.Props.Get(PropName, true) || taleManager == null
            || TaleNarrationBindings.PlayerHasRequestQuest())
        {
            _labels.Clear();
            return;
        }

        var now = TaleNarrationBindings.GameNow();
        var surfacing = taleManager.Surfacing.Current;
        var wanted = new Dictionary<int, (Entity, string, uint)>();
        foreach (var (npcId, eNpc) in nogame.tools.NpcLabels.MaterialisedNpcs(_engine))
        {
            if (!eNpc.IsAlive || wanted.ContainsKey(npcId)) continue;
            if (!surfacing.IsSurfaced(npcId, OpportunityKind.Request)) continue;
            var offer = taleManager.FindPlayerOffer(npcId, now);
            if (offer == null) continue;
            wanted[npcId] = (eNpc, Marker, ColorOf(taleManager.PlayerRequests.Registry.Get(offer.Type)));
        }
        _labels.Sync(_engine, wanted);
    }


    private void _onLogicalFrame(object sender, float dt)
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
