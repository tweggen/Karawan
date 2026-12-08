using engine;
using engine.behave;
using engine.tale;
using static engine.Logger;

namespace nogame.characters.citizen;


/**
 * TALE S4b (KAR-541; docs/tale/plans/proposed/TALE-S4B-CONFRONTATION.md §2.2): the NPC confronts
 * the player - the fifth part of TaleEntityStrategy, beside activity, travel, flee and recover.
 *
 * Its behaviour (ConfrontBehavior) turns to the player, closes in and - from B-b - strikes, and
 * breaks off when the player gets away, boards the ship, nothing happens for a while, or the NPC
 * gets too afraid. Whatever ends it, OnExit reports the end with its reason (`purged` when a
 * fragment purge detaches the NPC mid-fight) and stamps the confrontation cooldown.
 */
public class ConfrontStrategyPart : AEntityStrategyPart
{
    private static readonly engine.Dc _dc = engine.Dc.TaleEntity;

    public required int NpcId { get; init; }
    public required CharacterModelDescription CharacterModelDescription { get; init; }
    public required TaleManager TaleManager { get; init; }

    /** Why it ended; set before the part gives up, read by TaleEntityStrategy.GiveUpStrategy. */
    public string EndReason { get; private set; }

    private bool _ending;


    /**
     * End the confrontation for <paramref name="reason"/> (logical thread). The first reason
     * counts; the part gives up on the next event pass, never from inside a behaviour's frame.
     */
    public void BreakOff(string reason)
    {
        if (_ending) return;
        _ending = true;
        EndReason = reason;
        Trace(_dc, $"NPC {NpcId} breaks off the confrontation: {reason}.");
        _engine.QueueEventHandler(() => Controller.GiveUpStrategy(this));
    }


    /** For a transition the strategy makes itself (a hit that sends the NPC fleeing). */
    public void NoteEnd(string reason)
    {
        if (_ending) return;
        _ending = true;
        EndReason = reason;
    }


    /*
     * B-c (KAR-546, plan §2.6): the outcome, applied to the attacker through the S1 pipeline: it
     * beat the player (and keeps what it took), lost (fled), or the fight just ended. A vehicle
     * knocking it over and a purge are no outcome of the fight.
     */
    private void _reportOutcome(string reason)
    {
        PlayerAction action = reason switch
        {
            ConfrontEvents.ReasonKnockout => PlayerAction.BeatPlayer,
            ConfrontEvents.ReasonFled => PlayerAction.LostToPlayer,
            ConfrontEvents.ReasonDistance or ConfrontEvents.ReasonShip
                or ConfrontEvents.ReasonTimeout or ConfrontEvents.ReasonBlocked => PlayerAction.FightBrokenOff,
            _ => PlayerAction.None
        };
        if (action == PlayerAction.None) return;
        float cash = 0f;
        if (action == PlayerAction.BeatPlayer
            && nogame.modules.fight.KnockoutModule.LastMugging is { } m && m.NpcId == NpcId) cash = m.Cash;
        var at = _entity.IsAlive && _entity.Has<engine.joyce.components.Transform3ToWorld>()
            ? _entity.Get<engine.joyce.components.Transform3ToWorld>().Matrix.Translation
            : System.Numerics.Vector3.Zero;
        nogame.modules.tale.PlayerActionReporter.Report(NpcId, action, at, cash);
    }


    public override void OnEnter()
    {
        _ending = false;
        EndReason = null;
        _entity.Set(new engine.behave.components.Behavior(new ConfrontBehavior(this, NpcId, CharacterModelDescription))
        {
            /*
             * KAR-551: never culled. The behaviour ends the fight itself when the player gets
             * further than BreakOffDistance - but BehaviorSystem stops calling Behave from
             * MaxDistance on, so with MaxDistance = BreakOffDistance a fighter that ended up 30 m
             * away (a backup joining from 25 m beside the instigator, the player boarding a
             * ship that stands elsewhere) was never called again: no end, and invisible.
             */
            MaxDistance = short.MaxValue
        });
        // "<npc>" for the instigator, "<npc>:backup" for a groupmate who joined (T3, KAR-547).
        bool backup = TaleManager.Confrontations.Instigator is int i && i >= 0 && i != NpcId;
        if (engine.DebugFilter.Is(_dc) && _entity.IsAlive && _entity.Has<engine.joyce.components.Transform3ToWorld>()
            && nogame.modules.tale.TaleNarrationBindings.TryGetGameState() is { } gs)
            Trace(_dc, $"NPC {NpcId} starts confronting the player{(backup ? " as a backup" : "")} at "
                       + $"{System.Numerics.Vector3.Distance(_entity.Get<engine.joyce.components.Transform3ToWorld>().Matrix.Translation, gs.PlayerPosition):F1} m "
                       + $"(it at {_entity.Get<engine.joyce.components.Transform3ToWorld>().Matrix.Translation}, the player at {(System.Numerics.Vector3)gs.PlayerPosition}).");
        ConfrontEvents.Push(ConfrontEvents.Started, backup ? $"{NpcId}:backup" : NpcId.ToString());
    }


    public override void OnExit()
    {
        if (_entity.IsAlive && _entity.Has<engine.behave.components.Behavior>())
            _entity.Remove<engine.behave.components.Behavior>();
        string reason = EndReason ?? ConfrontEvents.ReasonPurged;
        EndReason = reason;
        TaleManager.Confrontations.End(NpcId, nogame.modules.tale.TaleNarrationBindings.GameNow());
        _reportOutcome(reason);
        ConfrontEvents.Push(ConfrontEvents.Ended, $"{NpcId}:{reason}");
    }
}
