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


    public override void OnEnter()
    {
        _ending = false;
        EndReason = null;
        _entity.Set(new engine.behave.components.Behavior(new ConfrontBehavior(this, NpcId, CharacterModelDescription))
        {
            MaxDistance = (short)ConfrontationRules.BreakOffDistance
        });
        ConfrontEvents.Push(ConfrontEvents.Started, NpcId.ToString());
    }


    public override void OnExit()
    {
        if (_entity.IsAlive && _entity.Has<engine.behave.components.Behavior>())
            _entity.Remove<engine.behave.components.Behavior>();
        string reason = EndReason ?? ConfrontEvents.ReasonPurged;
        EndReason = reason;
        TaleManager.Confrontations.End(NpcId, nogame.modules.tale.TaleNarrationBindings.GameNow());
        ConfrontEvents.Push(ConfrontEvents.Ended, $"{NpcId}:{reason}");
    }
}
