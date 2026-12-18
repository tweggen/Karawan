using System.Collections.Generic;
using System.Numerics;
using DefaultEcs;
using engine;
using engine.draw;
using engine.tale;
using engine.tale.components;

namespace nogame.modules.fight;


/**
 * KAR-590 (docs/tale/plans/proposed/TALE-FIGHT-STRATEGIES.md §3.6, owner D5): vitality on screen
 * during a fight.
 *
 *   - Over each NPC fighting the player (an entity with FightHealth: the lead and any backups) a
 *     label with its name and a gauge behind it: its fight health. Names make the world relatable
 *     (owner, 2026-12-16). Shown while the fight runs and for FightHudRules.LingerSeconds after it
 *     ended, so the player sees the knock-down.
 *   - The player's own health as a bar in the same style, during a fight and as long after. The
 *     number in Scores stays.
 *   - Nothing for NPCs outside a fight: no player-facing standing display (owner).
 *   - KAR-592 (D10): the player's stamina as a thin gauge under the health bar - while the health
 *     bar shows, and whenever stamina is not full (running, punching), so a sprint shows it too.
 *
 *   - KAR-603 (C4): the NPC the player is locked on to has its name in gold.
 *
 * Refreshed at most 10 times a second on the logical thread. The labels are NpcLabels', as the TALE
 * overlay's and the request markers' are.
 */
public class FightHudModule : AModule
{
    public const string LabelEntityName = "nogame.fight.hudLabel";

    private const uint NameColor = 0xffffffff;
    /** KAR-603: the name of the NPC the player is locked on to. */
    private const uint LockedNameColor = 0xffffcc33;
    private const uint NpcGaugeColor = 0xccdd3322;      // red, ARGB as the OSD's other colours
    private const uint PlayerGaugeColor = 0xcc44aa22;   // the health number's green
    private const uint StaminaGaugeColor = 0xccddbb22;  // yellow
    private static readonly Vector2 StaminaBarSize = new(120f, 8f);
    private const uint BarBackground = 0x88000000;
    private static readonly Vector2 BarSize = new(120f, 20f);
    private const uint BarFontSize = 14;

    /** KAR-603: the NPC whose bar is marked as the lock's target; negative when none. */
    public int MarkedNpcId { get; private set; } = -1;

    /** The running module, for the test verbs (test.fight.hud); null when none runs. */
    public static FightHudModule Current { get; private set; }

    private sealed class Shown
    {
        public Entity ENpc;
        public string Name;
        public float Value, Max;
        /** Seconds since its fight ended; negative while it runs. */
        public float SinceEnd = -1f;
    }

    private readonly Dictionary<int, Shown> _shown = new();
    private float _sinceRefresh;
    private Entity _ePlayerBar;
    private Entity _eStaminaBar;
    private float _playerSinceEnd = FightHudRules.LingerSeconds;

    private nogame.tools.NpcLabels _labelsBuilt;
    private nogame.tools.NpcLabels _labels => _labelsBuilt ??= new nogame.tools.NpcLabels
    {
        EntityName = LabelEntityName,
        Offset = new Vector3(0f, 2.3f, 0f),
        MaxDistance = 40f,
        FontSize = BarFontSize,
        Size = BarSize,
        FillColor = BarBackground
    };


    /** What the bar over <paramref name="npcId"/> shows now: its text and gauge, and the fight health behind it. */
    public bool TryRead(int npcId, out string text, out ushort gauge, out float value, out float max)
    {
        text = null; gauge = 0; value = 0f; max = 0f;
        if (!_shown.TryGetValue(npcId, out var shown) || !_labels.TryGetLabel(npcId, out var eLabel)) return false;
        ref var osd = ref eLabel.Get<engine.draw.components.OSDText>();
        text = osd.Text;
        gauge = osd.GaugeValue;
        value = shown.Value;
        max = shown.Max;
        return true;
    }


    /** The player's bar's gauge, or null while it is hidden. */
    public ushort? PlayerBarGauge =>
        _ePlayerBar.IsAlive ? _ePlayerBar.Get<engine.draw.components.OSDText>().GaugeValue : null;


    /** The player's stamina gauge, or null while it is hidden (KAR-592). */
    public ushort? StaminaBarGauge =>
        _eStaminaBar.IsAlive ? _eStaminaBar.Get<engine.draw.components.OSDText>().GaugeValue : null;


    /** Where the player's health bar sits: under the health number (Scores' OsdHealthDisplay), right-aligned with it. */
    private static readonly Vector2 PlayerBarAt = new(786f - 32f - BarSize.X, 48f + 48f + 40f - 5f);


    private void _refresh(float elapsed)
    {
        var tm = I.TryGet<TaleManager>();

        // Who fights now: every NPC entity with fight health.
        var fighting = new HashSet<int>();
        foreach (var e in _engine.GetEcsWorld().GetEntities().With<FightHealth>().With<TaleNpcId>().AsEnumerable())
        {
            int npcId = e.Get<TaleNpcId>().NpcId;
            var health = e.Get<FightHealth>();
            if (!_shown.TryGetValue(npcId, out var shown) || shown.ENpc != e)
            {
                shown = new Shown { ENpc = e, Name = _nameOf(tm, npcId) };
                _shown[npcId] = shown;
            }
            shown.Value = health.Value;
            shown.Max = health.Max;
            shown.SinceEnd = -1f;
            fighting.Add(npcId);
        }

        // Those whose fight ended linger, with their last value, then go.
        List<int> gone = null;
        foreach (var (npcId, shown) in _shown)
        {
            if (fighting.Contains(npcId)) continue;
            shown.SinceEnd = shown.SinceEnd < 0f ? elapsed : shown.SinceEnd + elapsed;
            if (!shown.ENpc.IsAlive || !FightHudRules.StillShown(shown.SinceEnd)) (gone ??= new()).Add(npcId);
        }
        if (gone != null) foreach (var npcId in gone) _shown.Remove(npcId);

        // KAR-603 (combat C4): the lock's target is marked - its name in gold.
        int locked = PlayerLockOn.TargetId;
        MarkedNpcId = locked >= 0 && _shown.ContainsKey(locked) ? locked : -1;
        var wanted = new Dictionary<int, (Entity, string, uint)>();
        foreach (var (npcId, shown) in _shown)
            wanted[npcId] = (shown.ENpc, shown.Name, npcId == MarkedNpcId ? LockedNameColor : NameColor);
        _labels.Sync(_engine, wanted);
        foreach (var (npcId, shown) in _shown)
            _labels.SetGauge(npcId, FightHudRules.GaugeOf(shown.Value, shown.Max), NpcGaugeColor);

        _refreshPlayerBar(fighting.Count > 0, elapsed);
        _refreshStaminaBar();
    }


    private void _refreshStaminaBar()
    {
        var budget = PlayerStaminaModule.Current?.Budget;
        bool show = budget != null && (_ePlayerBar.IsAlive || budget.Value < StaminaBudget.Max);
        if (!show)
        {
            if (_eStaminaBar.IsAlive) _eStaminaBar.Dispose();
            return;
        }
        if (!_eStaminaBar.IsAlive)
        {
            _eStaminaBar = _engine.CreateEntity("nogame.fight.playerStaminaBar");
            _eStaminaBar.Set(new engine.draw.components.OSDText(
                PlayerBarAt + new Vector2(0f, BarSize.Y + 2f), StaminaBarSize,
                "", BarFontSize, NameColor, BarBackground, HAlign.Center)
            {
                GaugeColor = StaminaGaugeColor
            });
        }
        _eStaminaBar.Get<engine.draw.components.OSDText>().GaugeValue =
            FightHudRules.GaugeOf(budget.Value, StaminaBudget.Max);
    }


    private static string _nameOf(TaleManager tm, int npcId)
    {
        string name = tm?.NameOf(tm.GetSchedule(npcId));
        return string.IsNullOrEmpty(name) ? $"#{npcId}" : name;
    }


    private void _refreshPlayerBar(bool anyFighting, float elapsed)
    {
        _playerSinceEnd = anyFighting ? -1f : _playerSinceEnd < 0f ? elapsed : _playerSinceEnd + elapsed;
        bool show = FightHudRules.StillShown(_playerSinceEnd);
        if (!show)
        {
            if (_ePlayerBar.IsAlive) _ePlayerBar.Dispose();
            return;
        }

        var gameState = nogame.modules.tale.TaleNarrationBindings.TryGetGameState();
        if (gameState == null) return;
        if (!_ePlayerBar.IsAlive)
        {
            _ePlayerBar = _engine.CreateEntity("nogame.fight.playerHealthBar");
            _ePlayerBar.Set(new engine.draw.components.OSDText(
                PlayerBarAt, BarSize,
                "You", BarFontSize, NameColor, BarBackground, HAlign.Center)
            {
                GaugeColor = PlayerGaugeColor
            });
        }
        _ePlayerBar.Get<engine.draw.components.OSDText>().GaugeValue =
            FightHudRules.GaugeOf(gameState.Health, FightHudRules.PlayerMaxHealth);
    }


    private void _onLogicalFrame(object sender, float dt)
    {
        _sinceRefresh += dt;
        if (_sinceRefresh < FightHudRules.RefreshInterval) return;
        float elapsed = _sinceRefresh;
        _sinceRefresh = 0f;
        _refresh(elapsed);
    }


    protected override void OnModuleDeactivate()
    {
        _engine.OnLogicalFrame -= _onLogicalFrame;
        _labels.Clear();
        _shown.Clear();
        if (_ePlayerBar.IsAlive) _ePlayerBar.Dispose();
        if (_eStaminaBar.IsAlive) _eStaminaBar.Dispose();
        if (Current == this) Current = null;
    }


    protected override void OnModuleActivate()
    {
        Current = this;
        _sinceRefresh = 0f;
        _engine.OnLogicalFrame += _onLogicalFrame;
    }
}
