using System;
using engine;
using engine.tale;
using nogame.modules.story;
using nogame.modules.tale;
using nogame.tools;
using static engine.Logger;

namespace nogame.characters.citizen;


/**
 * Starts a TALE NPC's conversation with the player - the sequence the stander
 * (TaleConversationBehavior), the walker (TaleWalkBehavior) and the walk-up (KAR-548) share. Each
 * owner keeps the ConversationTimeout it gets back, with its own end callback, and disposes it.
 * Logical thread.
 */
internal static class TaleConversationStarter
{
    private static readonly engine.Dc _dc = engine.Dc.TaleEntity;


    /**
     * Record the conversation, inject the NPC's props and resolve its script; null if there is
     * nothing to talk about (no schedule, or no current storylet without an override).
     */
    public static string Prepare(int npcId, string scriptOverride = null)
    {
        var taleManager = I.Get<TaleManager>();
        // A memory signal for persistence, no cooldown gate; re-engagement is bounded by Narration.
        taleManager.RecordConversation(npcId);
        var schedule = taleManager.GetSchedule(npcId);
        if (schedule == null)
        {
            Trace(_dc, $"NPC {npcId} schedule not found");
            return null;
        }
        string scriptName = scriptOverride;
        if (scriptName == null)
        {
            var currentStorylet = taleManager.GetCurrentStorylet(npcId);
            if (currentStorylet == null)
            {
                Trace(_dc, $"NPC {npcId} has no current storylet");
                return null;
            }
            TaleNarrationBindings.InjectNpcProps(schedule);
            return TaleNarrationBindings.ResolveScript(currentStorylet, schedule.Role);
        }
        TaleNarrationBindings.InjectNpcProps(schedule);
        return scriptName;
    }


    /**
     * Begin the session (TALE S1-c: it decides what the end applies), arm the watcher BEFORE
     * triggering so it catches the first node, and trigger the script.
     */
    public static ConversationTimeout Begin(Engine engine, int npcId, string scriptName, Action onEnded)
    {
        TaleNarrationBindings.BeginSession(npcId, scriptName);
        var timeout = new ConversationTimeout(engine, scriptName, onEnded);
        I.Get<Narration>().TriggerConversation(scriptName, npcId.ToString());
        return timeout;
    }
}
