using System;
using engine;
using engine.behave;
using engine.tale;
using nogame.modules.tale;
using nogame.tools;
using static engine.Logger;

namespace nogame.characters.citizen;


/**
 * Why an NPC walks up to the player, and what follows (KAR-548, plan §2.9): the script it opens
 * with (null: the NPC's own, as for "E to talk"), and what it records. S5 reuses the walk-up with
 * its own purposes.
 */
public interface IWalkUpPurpose
{
    string Script { get; }
    /** KAR-607: why it walks up, in tale.walkup.started / talking ("&lt;npc&gt;:&lt;kind&gt;"), so a script can tell a racket's walk-up from an ask's. */
    string Kind { get; }
    void OnStarted(NpcSchedule npc);
    void OnTalking(NpcSchedule npc);
    void OnEnded(NpcSchedule npc, string reason);
}


/**
 * The racket's offer (S4b T4): a member of a criminal group walks up and asks for protection
 * money. One try per group per game day - stamped on start, so a walk-up that breaks off costs
 * the day (else the driver would send the same NPC again a second later).
 */
public sealed class RacketOfferPurpose : IWalkUpPurpose
{
    public const string ScriptName = "tale.racket";
    public const string KindName = "racket";
    public string Script => ScriptName;
    public string Kind => KindName;

    public void OnStarted(NpcSchedule npc)
    {
        if (npc == null || npc.GroupId < 0) return;
        var tm = I.Get<TaleManager>();
        var now = TaleNarrationBindings.GameNow();
        tm.Racket.StampApproach(npc.ClusterIndex, npc.GroupId, now);
        // S5-c (owner D3): the racket's walk-up counts as the unsolicited approach of its 2 game hours.
        tm.WalkUps.Stamp(-1, now);
    }

    public void OnTalking(NpcSchedule npc) { }
    public void OnEnded(NpcSchedule npc, string reason) { }
}


/**
 * TALE S5-c (KAR-556; S5 plan §3.5b): an NPC who knows the player walks up with its own request.
 * The script is the NPC's own (null: resolved as for "E to talk", the offer props injected), so
 * its offer branch opens; declining it is declining the request (the script's cooldown and, for a
 * trust-gated one, favour_refused). Stamped on start (owner D3: one unsolicited walk-up per 2 game
 * hours, the same NPC once a game day), so a walk-up that breaks off is not repeated at once.
 */
public sealed class RequestOfferPurpose : IWalkUpPurpose
{
    public const string KindName = "ask";
    public string Script => null;
    public string Kind => KindName;

    public void OnStarted(NpcSchedule npc)
    {
        if (npc == null) return;
        I.Get<TaleManager>().WalkUps.Stamp(npc.NpcId, TaleNarrationBindings.GameNow());
    }

    public void OnTalking(NpcSchedule npc) { }
    public void OnEnded(NpcSchedule npc, string reason) { }
}


/**
 * TALE S4b T4 (KAR-548; plan §2.9): the NPC walks up to the player and starts a conversation - the
 * sixth part of TaleEntityStrategy. Its behaviour (WalkUpBehavior) walks, and asks the part to
 * talk when it is there; the part starts the conversation and gives up when it ends. Only one
 * walk-up runs at a time (RacketBook.WalkingUp). OnExit (incl. a purge) cancels a dialogue that
 * is still this NPC's and stamps no confrontation cooldown: the offerer may enforce a second later.
 */
public class WalkUpStrategyPart : AEntityStrategyPart
{
    private static readonly engine.Dc _dc = engine.Dc.TaleEntity;

    public required int NpcId { get; init; }
    public required CharacterModelDescription CharacterModelDescription { get; init; }
    public required TaleManager TaleManager { get; init; }

    /** Set before the strategy triggers this part. */
    public IWalkUpPurpose Purpose { get; set; }

    public string EndReason { get; private set; }
    public bool Talking { get; private set; }

    private bool _ending;
    private ConversationTimeout _conversation;


    /** No conversation or scene runs (a narration may be interrupted): a walk-up may start, and may start talking. */
    public static bool MayTalk() =>
        TaleNarrationBindings.Session == null && I.Get<nogame.modules.story.Narration>().MayStartTalking();


    public void BreakOff(string reason)
    {
        if (_ending) return;
        _ending = true;
        EndReason = reason;
        Trace(_dc, $"NPC {NpcId} ends its walk-up: {reason}.");
        _engine.QueueEventHandler(() => Controller.GiveUpStrategy(this));
    }


    /** For a transition the strategy makes itself (a hit). */
    public void NoteEnd(string reason)
    {
        if (_ending) return;
        _ending = true;
        EndReason = reason;
    }


    /** The behaviour is there: start the conversation (logical thread). */
    public void Talk()
    {
        if (_ending || Talking) return;
        if (!MayTalk()) { BreakOff(ConfrontEvents.ReasonBusy); return; }
        string script = TaleConversationStarter.Prepare(NpcId, Purpose?.Script);
        if (script == null) { BreakOff(ConfrontEvents.ReasonBusy); return; }
        Talking = true;
        _conversation = TaleConversationStarter.Begin(_engine, NpcId, script, _onConversationEnded);
        ConfrontEvents.Push(ConfrontEvents.WalkUpTalking, ConfrontEvents.WalkUpCode(NpcId, Purpose?.Kind));
        Purpose?.OnTalking(TaleManager.GetSchedule(NpcId));
    }


    private void _onConversationEnded()
    {
        _conversation = null;
        BreakOff(ConfrontEvents.ReasonDone);
    }


    public override void OnEnter()
    {
        _ending = false;
        EndReason = null;
        Talking = false;
        TaleManager.Racket.WalkingUp = NpcId;
        Purpose?.OnStarted(TaleManager.GetSchedule(NpcId));
        _entity.Set(new engine.behave.components.Behavior(new WalkUpBehavior(this, NpcId, CharacterModelDescription))
        {
            // KAR-551: never culled - it gives up past GiveUpDistance itself, which a cull at that
            // same distance would never let it see (see ConfrontStrategyPart).
            MaxDistance = short.MaxValue
        });
        ConfrontEvents.Push(ConfrontEvents.WalkUpStarted, ConfrontEvents.WalkUpCode(NpcId, Purpose?.Kind));
    }


    public override void OnExit()
    {
        if (_entity.IsAlive && _entity.Has<engine.behave.components.Behavior>())
            _entity.Remove<engine.behave.components.Behavior>();
        string reason = EndReason ?? ConfrontEvents.ReasonPurged;
        var c = _conversation;
        _conversation = null;
        if (c != null)
        {
            // Still this NPC's dialogue: end it - there is nobody left to talk to.
            if (TaleNarrationBindings.Session?.NpcId == NpcId) c.CancelNow();
            c.Dispose();
        }
        if (TaleManager.Racket.WalkingUp == NpcId) TaleManager.Racket.WalkingUp = -1;
        Purpose?.OnEnded(TaleManager.GetSchedule(NpcId), reason);
        ConfrontEvents.Push(ConfrontEvents.WalkUpEnded, $"{NpcId}:{reason}");
        Talking = false;
    }
}
