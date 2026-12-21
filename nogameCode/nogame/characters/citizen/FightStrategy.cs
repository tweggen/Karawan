using System;
using engine;
using engine.behave;
using engine.behave.strategies;
using engine.tale;
using engine.tale.components;
using static engine.Logger;

namespace nogame.characters.citizen;


/**
 * KAR-587 (docs/tale/plans/proposed/TALE-FIGHT-STRATEGIES.md §3.3): an NPC fighting the player - the
 * `confront` part of TaleEntityStrategy, itself a strategy of parts (engine.tale.FightParts):
 *   - `engage` (ConfrontStrategyPart + ConfrontBehavior): notice, close in, strike, stagger;
 *   - `hold` (HoldStrategyPart + HoldBehavior, KAR-589): wait for a turn at a distance, facing the player;
 *   - `down` (KnockedDownStrategyPart + KnockedDownBehavior): at 0 fight health it falls, lies for
 *     FightPhases.DownSeconds and gets up.
 *
 * KAR-589 (§3.5): which part comes next is the NPC's IFightTactic's (FightTactics.For) - asked when a
 * part gives up, and every FightTactics.RethinkSeconds while engaging or holding (Rethink). When the
 * tactic ends the fight, it gives up to the parent, which resumes the routine the NPC was in. A new
 * individual strategy is a new tactic plus its parts, registered here.
 *
 * The fight as a whole lives here: its end reason (the first one counts), its fight health
 * (components.FightHealth on the entity while it runs), what its parts share (FightState), and what
 * its end reports - in OnExit, whatever ends it (`purged` when a fragment purge detaches the NPC
 * mid-fight).
 */
public class FightStrategy : AOneOfStrategy
{
    private static readonly engine.Dc _dc = engine.Dc.TaleEntity;

    private readonly IStrategyController _parent;
    private readonly ConfrontStrategyPart _engage;
    private readonly HoldStrategyPart _hold;
    private readonly KnockedDownStrategyPart _down;
    private IFightTactic _tactic = BrawlTactic.Instance;

    public int NpcId { get; }
    public TaleManager TaleManager { get; }

    /** Why it ended; set before it gives up, read by TaleEntityStrategy.GiveUpStrategy. */
    public string EndReason { get; private set; }

    /** KAR-589: what the parts' behaviours share across a change of part. */
    internal FightState State { get; } = new();

    /** KAR-589: the tactic of the fight now running. */
    public IFightTactic Tactic => _tactic;

    private bool _ending;
    /** A give-up queued by an earlier fight of this NPC's must not end this one. */
    private int _generation;


    public FightStrategy(IStrategyController parent, int npcId, CharacterModelDescription cmd, TaleManager taleManager)
    {
        _parent = parent;
        NpcId = npcId;
        TaleManager = taleManager;
        _engage = new ConfrontStrategyPart
        {
            Controller = this,
            Fight = this,
            NpcId = npcId,
            CharacterModelDescription = cmd
        };
        _hold = new HoldStrategyPart
        {
            Controller = this,
            Fight = this,
            NpcId = npcId,
            CharacterModelDescription = cmd
        };
        _down = new KnockedDownStrategyPart
        {
            Controller = this,
            NpcId = npcId,
            CharacterModelDescription = cmd
        };
        Strategies = new()
        {
            { FightParts.Engage, _engage },
            { FightParts.Hold, _hold },
            { FightParts.Down, _down }
        };
    }


    /** KAR-589: the tactic's first part - `engage`, or `hold` for a backup that joins with both tokens taken. */
    public override string GetStartStrategy()
    {
        var move = _tactic.Next(_situation(null, _playerDistance()));
        if (move.Ends) return FightParts.Engage;
        _prepare(move);
        Trace(_dc, $"NPC {NpcId}: {_tactic.Id} starts with {move.Part}.");
        return move.Part;
    }


    private string _partOf(IStrategyPart part) =>
        ReferenceEquals(part, _engage) ? FightParts.Engage
        : ReferenceEquals(part, _hold) ? FightParts.Hold
        : ReferenceEquals(part, _down) ? FightParts.Down
        : null;


    /** A move's parameters, before its part is entered. */
    private void _prepare(FightMove move)
    {
        if (move.Part == FightParts.Hold) _hold.Distance = move.Distance > 0f ? move.Distance : BrawlTactic.HoldDistance;
    }


    /** How far the player is, on the ground plane; far when unknown. */
    private float _playerDistance()
    {
        var gs = nogame.modules.tale.TaleNarrationBindings.TryGetGameState();
        if (gs == null || !_entity.IsAlive) return float.MaxValue;
        var at = State.Placed ? State.Position
            : _entity.Has<engine.joyce.components.Transform3ToWorld>()
                ? _entity.Get<engine.joyce.components.Transform3ToWorld>().Matrix.Translation
                : (System.Numerics.Vector3?)null;
        if (at == null) return float.MaxValue;
        return ((gs.PlayerPosition - at.Value) with { Y = 0f }).Length();
    }


    /** KAR-589: what the tactic reads, now. */
    private FightSituation _situation(string currentPart, float playerDistance)
    {
        var npc = TaleManager.GetSchedule(NpcId);
        var (role, allies, alliesHealth, tokenFree) = TaleManager.Confrontations.SituationOf(NpcId);
        // No fight health on the entity (not set yet, or gone): unknown, which is not down.
        float health = 1f, max = 1f;
        if (_entity.IsAlive && _entity.Has<FightHealth>())
        {
            var h = _entity.Get<FightHealth>();
            health = h.Value;
            max = h.Max;
        }
        float Prop(string name, float fallback) =>
            npc?.Properties != null && npc.Properties.TryGetValue(name, out var v) ? v : fallback;
        return new FightSituation(
            Style: TaleManager.FightStyleOf(npc),
            Role: role,
            CurrentPart: currentPart,
            BrokenOff: EndReason != null,
            WentDown: EndReason == ConfrontEvents.ReasonDown,
            Health: health,
            MaxHealth: max,
            Fear: Prop("fear", 0f),
            Anger: Prop("anger", 0f),
            Morality: Prop("morality", GroupAggregates.DefaultMorality),
            Allies: allies,
            AlliesHealth: alliesHealth,
            TokenFree: tokenFree,
            PlayerDistance: playerDistance);
    }


    /**
     * KAR-589 (§3.5): the re-think, from the active part's behaviour every FightTactics.RethinkSeconds
     * (logical thread). If the tactic wants another part, the change is queued - never made from
     * inside a behaviour's frame - and dropped if the fight ended or changed part meanwhile. A tactic
     * ends a fight only when a part gives up, never here.
     */
    public void Rethink(float playerDistance)
    {
        if (_ending) return;
        var active = GetActiveStrategy();
        string part = _partOf(active);
        if (part != FightParts.Engage && part != FightParts.Hold) return;
        var move = _tactic.Next(_situation(part, playerDistance));
        if (move.Ends || move.Part == part) return;
        int generation = _generation;
        _engine.QueueEventHandler(() =>
        {
            if (generation != _generation || _ending || !ReferenceEquals(GetActiveStrategy(), active)) return;
            Trace(_dc, $"NPC {NpcId}: {_tactic.Id} goes from {part} to {move.Part} at {playerDistance:F1} m.");
            _prepare(move);
            TriggerStrategy(move.Part);
        });
    }


    /**
     * End the fight for <paramref name="reason"/> (logical thread). The first reason counts; the
     * part gives up on the next event pass, never from inside a behaviour's frame. "down" goes on to
     * the `down` part instead of ending at once.
     */
    public void BreakOff(string reason)
    {
        if (_ending) return;
        _ending = true;
        EndReason = reason;
        Trace(_dc, $"NPC {NpcId} breaks off the confrontation: {reason}.");
        int generation = _generation;
        var part = GetActiveStrategy();
        _engine.QueueEventHandler(() =>
        {
            if (generation == _generation) GiveUpStrategy(part);
        });
    }


    /** For a transition the parent makes itself (a vehicle, a hit that is not the player's). */
    public void NoteEnd(string reason)
    {
        if (_ending) return;
        _ending = true;
        EndReason = reason;
    }


    /**
     * A landed punch of the player's (logical thread): lowers the fight health by the style's
     * PunchDamage. At 0 the NPC goes down.
     *
     * @returns true when it is down now.
     */
    public bool TakePunch(float factor = 1f)
    {
        if (!_entity.IsAlive || !_entity.Has<FightHealth>()) return false;
        ref var health = ref _entity.Get<FightHealth>();
        var npc = TaleManager.GetSchedule(NpcId);
        health.Value = FightHealthRules.AfterPunch(health.Value, TaleManager.FightStyleOf(npc), factor);
        TaleManager.Confrontations.ReportFightHealth(NpcId, health.Max > 0f ? health.Value / health.Max : 0f);
        Trace(_dc, $"NPC {NpcId}: fight health {health.Value:F0} of {health.Max:F0}.");
        if (!FightHealthRules.IsDown(health.Value)) return false;
        BreakOff(ConfrontEvents.ReasonDown);
        return true;
    }


    public override void GiveUpStrategy(IStrategyPart strategy)
    {
        if (strategy == null || !ReferenceEquals(strategy, GetActiveStrategy()))
        {
            Trace(_dc, $"NPC {NpcId}: a stale give-up from an inactive fight part, ignored.");
            return;
        }

        string ended = _partOf(strategy);
        var move = _tactic.Next(_situation(ended, _playerDistance()));
        if (!move.Ends)
        {
            Trace(_dc, $"NPC {NpcId}: {ended} ends ({EndReason}), {_tactic.Id} goes on with {move.Part}.");
            _prepare(move);
            TriggerStrategy(move.Part);
            if (move.Part == FightParts.Down)
            {
                ConfrontEvents.Push(ConfrontEvents.Down, NpcId.ToString());
                // KAR-611 (owner): losing a fight kills - it falls and never gets up.
                if (TaleManager.Kill(NpcId, ConfrontEvents.KilledInFight))
                    ConfrontEvents.Push(ConfrontEvents.Killed, $"{NpcId}:{ConfrontEvents.KilledInFight}");
            }
            return;
        }

        if (ended == FightParts.Down && !TaleManager.IsDead(NpcId)) ConfrontEvents.Push(ConfrontEvents.Up, NpcId.ToString());
        _parent.GiveUpStrategy(this);
    }


    public override void OnEnter()
    {
        ++_generation;
        _ending = false;
        EndReason = null;
        State.Reset();

        var npc = TaleManager.GetSchedule(NpcId);
        var style = TaleManager.FightStyleOf(npc);
        float max = FightHealthRules.StartHealth(npc, style);
        if (_entity.IsAlive) _entity.Set(new FightHealth { Value = max, Max = max });
        TaleManager.Confrontations.ReportFightHealth(NpcId, 1f);

        // "<npc>" for the lead, "<npc>:backup" for an NPC who joined its encounter (T3, KAR-547/588).
        var role = TaleManager.Confrontations.RoleOf(NpcId) ?? FightRole.Lead;
        bool backup = role == FightRole.Backup;
        _tactic = FightTactics.For(npc, style, role);
        if (engine.DebugFilter.Is(_dc) && _entity.IsAlive && _entity.Has<engine.joyce.components.Transform3ToWorld>()
            && nogame.modules.tale.TaleNarrationBindings.TryGetGameState() is { } gs)
            Trace(_dc, $"NPC {NpcId} starts confronting the player{(backup ? " as a backup" : "")} at "
                       + $"{System.Numerics.Vector3.Distance(_entity.Get<engine.joyce.components.Transform3ToWorld>().Matrix.Translation, gs.PlayerPosition):F1} m "
                       + $"with fight health {max:F0}.");
        ConfrontEvents.Push(ConfrontEvents.Started, backup ? $"{NpcId}:backup" : NpcId.ToString());
        if (backup && TaleManager.Confrontations.Current is { } encounter)
            ConfrontEvents.Push(ConfrontEvents.Joined, $"{NpcId}:{encounter.Id}:{encounter.JoinPolicy?.Id}");

        base.OnEnter();
    }


    public override void OnExit()
    {
        ++_generation;
        base.OnExit();
        if (_entity.IsAlive && _entity.Has<FightHealth>()) _entity.Remove<FightHealth>();
        string reason = EndReason ?? ConfrontEvents.ReasonPurged;
        EndReason = reason;
        TaleManager.Confrontations.End(NpcId, nogame.modules.tale.TaleNarrationBindings.GameNow(), reason);
        _reportOutcome(reason);
        ConfrontEvents.Push(ConfrontEvents.Ended, $"{NpcId}:{reason}");
    }


    private void _reportOutcome(string reason)
    {
        PlayerAction action = FightPhases.OutcomeOf(reason);
        if (action == PlayerAction.None) return;
        float cash = 0f;
        if (action == PlayerAction.BeatPlayer
            && nogame.modules.fight.KnockoutModule.LastMugging is { } m && m.NpcId == NpcId) cash = m.Cash;
        var at = _entity.IsAlive && _entity.Has<engine.joyce.components.Transform3ToWorld>()
            ? _entity.Get<engine.joyce.components.Transform3ToWorld>().Matrix.Translation
            : System.Numerics.Vector3.Zero;
        nogame.modules.tale.PlayerActionReporter.Report(NpcId, action, at, cash);
        ConfrontEvents.Push(ConfrontEvents.Outcome, $"{NpcId}:{PlayerActionClassifier.InteractionId(action)}");
    }
}
