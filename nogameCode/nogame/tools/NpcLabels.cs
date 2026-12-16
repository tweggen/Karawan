using System.Collections.Generic;
using System.Numerics;
using DefaultEcs;
using engine;
using engine.draw.components;
using engine.joyce;
using engine.tale.components;

namespace nogame.tools;

/**
 * Text labels floating over materialised TALE NPCs, one per NPC id, kept in step with the
 * world: created when wanted, updated when their text changes, removed when the NPC is no
 * longer materialised or no longer wanted.
 *
 * Shared by the TALE debug overlay (S0 W7) and the request markers (KAR-515). It keeps its
 * own npcId -> label map because the real death paths dispose NPC entities without walking
 * their children (only HierarchyApi.Delete is recursive), so a label whose NPC is gone would
 * otherwise stay behind. Logical thread only.
 */
public sealed class NpcLabels
{
    public required string EntityName { get; init; }
    public Vector3 Offset { get; init; } = new(0f, 2.2f, 0f);
    public float MaxDistance { get; init; } = 40f;
    public uint FontSize { get; init; } = 12;
    public Vector2 Size { get; init; } = new(200f, 30f);
    /** KAR-590: the label's background (ARGB); transparent by default. A gauge's empty part shows on it. */
    public uint FillColor { get; init; } = 0x00000000;

    private sealed class Label
    {
        public Entity ENpc;
        public Entity ELabel;
        public string Text;
        public uint Color;
    }

    private readonly Dictionary<int, Label> _labels = new();


    public int Count => _labels.Count;


    /** The materialised TALE NPCs, collected before anything is created (creating would change the set). */
    public static List<(int NpcId, Entity ENpc)> MaterialisedNpcs(Engine engine)
    {
        var npcs = new List<(int, Entity)>();
        foreach (var e in engine.GetEcsWorld().GetEntities().With<TaleNpcId>().AsEnumerable())
            npcs.Add((e.Get<TaleNpcId>().NpcId, e));
        return npcs;
    }


    /**
     * Make the labels exactly <paramref name="wanted"/>: npc id -> (entity, text, colour).
     * Labels not in it are removed.
     */
    public void Sync(Engine engine, IReadOnlyDictionary<int, (Entity ENpc, string Text, uint Color)> wanted)
    {
        foreach (var (npcId, w) in wanted)
        {
            if (_labels.TryGetValue(npcId, out var label))
            {
                if (label.ENpc != w.ENpc || !label.ELabel.IsAlive || label.Color != w.Color)
                {
                    // Re-materialised as a new entity, gone down with its parent, or recoloured.
                    _delete(label);
                    label.ENpc = w.ENpc;
                    label.ELabel = _create(engine, w.ENpc, w.Text, w.Color);
                    label.Text = w.Text;
                    label.Color = w.Color;
                }
                else if (label.Text != w.Text)
                {
                    label.ELabel.Get<OSDText>().Text = w.Text;
                    label.Text = w.Text;
                }
            }
            else
            {
                _labels[npcId] = new Label
                {
                    ENpc = w.ENpc, ELabel = _create(engine, w.ENpc, w.Text, w.Color), Text = w.Text, Color = w.Color
                };
            }
        }

        List<int> gone = null;
        foreach (var (npcId, label) in _labels)
        {
            if (!wanted.ContainsKey(npcId) || !label.ENpc.IsAlive) (gone ??= new()).Add(npcId);
        }
        if (gone == null) return;
        foreach (var npcId in gone)
        {
            _delete(_labels[npcId]);
            _labels.Remove(npcId);
        }
    }


    /**
     * KAR-590: a gauge behind the label's text (OSDText.GaugeValue, 0..4095 of its width, in
     * <paramref name="color"/>), as the speed display has one. Call after Sync; harmless for an
     * id with no label.
     */
    public void SetGauge(int npcId, ushort value, uint color)
    {
        if (!_labels.TryGetValue(npcId, out var label) || !label.ELabel.IsAlive) return;
        ref var osd = ref label.ELabel.Get<OSDText>();
        osd.GaugeValue = value;
        osd.GaugeColor = color;
    }


    /** The label entity over <paramref name="npcId"/>, if it has one (tests read what it shows). */
    public bool TryGetLabel(int npcId, out Entity eLabel)
    {
        eLabel = default;
        if (!_labels.TryGetValue(npcId, out var label) || !label.ELabel.IsAlive) return false;
        eLabel = label.ELabel;
        return true;
    }


    public void Clear()
    {
        foreach (var label in _labels.Values) _delete(label);
        _labels.Clear();
    }


    private Entity _create(Engine engine, in Entity eNpc, string text, uint color)
    {
        var eLabel = engine.CreateEntity(EntityName);
        eLabel.Set(new OSDText(
            new Vector2(-Size.X / 2f, 0f), Size,
            text, FontSize, color,
            FillColor, global::engine.draw.HAlign.Center) { MaxDistance = MaxDistance, CameraMask = 1 });
        I.Get<HierarchyApi>().SetParent(eLabel, eNpc);
        I.Get<TransformApi>().SetTransforms(eLabel, true, 0x00000001, Quaternion.Identity, Offset);
        return eLabel;
    }


    private static void _delete(Label label)
    {
        if (label.ELabel.IsAlive) label.ELabel.Dispose();
    }
}
