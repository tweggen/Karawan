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
 * `confront` part of TaleEntityStrategy, itself a strategy of parts (FightPhases):
 *   - `engage` (ConfrontStrategyPart + ConfrontBehavior): notice, close in, strike, stagger;
 *   - `down` (KnockedDownStrategyPart + KnockedDownBehavior): at 0 fight health it falls, lies for
 *     FightPhases.DownSeconds and gets up.
 * Then it gives up to the parent, which resumes the routine the NPC was in.
 *
 * The fight as a whole lives here: its end reason (the first one counts), its fight health
 * (components.FightHealth on the entity while it runs), and what its end reports - in OnExit,
 * whatever ends it (`purged` when a fragment purge detaches the NPC mid-fight).
 */
public class FightStrategy : AOneOfStrategy
{
    private static readonly engine.Dc _dc = engine.Dc.TaleEntity;

    private readonly IStrategyController _parent;
    private readonly ConfrontStrategyPart _engage;
    private readonly KnockedDownStrategyPart _down;

    public int NpcId { get; }
    public TaleManager TaleManager { get; }

    /** Why it ended; set before it gives up, read by TaleEntityStrategy.GiveUpStrategy. */
    public string EndReason { get; private set; }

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
        _down = new KnockedDownStrategyPart
        {
            Controller = this,
            NpcId = npcId,
            CharacterModelDescription = cmd
        };
        Strategies = new()
        {
            { FightPhases.Engage, _engage },
            { FightPhases.Down, _down }
        };
    }


    public override string GetStartStrategy() => FightPhases.Engage;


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
        _engine.QueueEventHandler(() =>
        {
            if (generation == _generation) GiveUpStrategy(_engage);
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
    public bool TakePunch()
    {
        if (!_entity.IsAlive || !_entity.Has<FightHealth>()) return false;
        ref var health = ref _entity.Get<FightHealth>();
        var npc = TaleManager.GetSchedule(NpcId);
        health.Value = FightHealthRules.AfterPunch(health.Value, TaleManager.FightStyleOf(npc));
        Trace(_dc, $"NPC {NpcId}: fight health {health.Value:F0} of {health.Max:F0}.");
        if (!FightHealthRules.IsDown(health.Value)) return false;
        BreakOff(ConfrontEvents.ReasonDown);
        return true;
    }


    public override void GiveUpStrategy(IStrategyPart strategy)
    {
        if (!ReferenceEquals(strategy, GetActiveStrategy()))
        {
            Trace(_dc, $"NPC {NpcId}: a stale give-up from an inactive fight part, ignored.");
            return;
        }

        string ended = ReferenceEquals(strategy, _engage) ? FightPhases.Engage : FightPhases.Down;
        string next = FightPhases.After(ended, EndReason);
        if (next != null)
        {
            Trace(_dc, $"NPC {NpcId}: {ended} ends ({EndReason}), {next} follows.");
            TriggerStrategy(next);
            if (next == FightPhases.Down) ConfrontEvents.Push(ConfrontEvents.Down, NpcId.ToString());
            return;
        }

        if (ended == FightPhases.Down) ConfrontEvents.Push(ConfrontEvents.Up, NpcId.ToString());
        _parent.GiveUpStrategy(this);
    }


    public override void OnEnter()
    {
        ++_generation;
        _ending = false;
        EndReason = null;

        var npc = TaleManager.GetSchedule(NpcId);
        float max = FightHealthRules.StartHealth(npc, TaleManager.FightStyleOf(npc));
        if (_entity.IsAlive) _entity.Set(new FightHealth { Value = max, Max = max });

        // "<npc>" for the lead, "<npc>:backup" for an NPC who joined its encounter (T3, KAR-547/588).
        bool backup = TaleManager.Confrontations.RoleOf(NpcId) == FightRole.Backup;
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
