using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using engine;
using engine.quest.components;
using engine.tale;
using static engine.Logger;

namespace nogame.quests.Request;

/**
 * TALE S3-c (KAR-506): owns the request quest's creator and hands an accepted PlayerRequest
 * to the quest factory, which takes no payload (QuestFactory.TriggerQuest).
 *
 * Creator ids are handed out in registration order and saves store them, so this module
 * depends on HelloFishmongerModule (which depends on the taxi's): its creator registers
 * after theirs and their ids stay what saves expect.
 */
public class RequestQuestModule : AModule
{
    public RequestQuestCreator QuestCreator { get; private set; }

    private PlayerRequest _pending;


    public override IEnumerable<IModuleDependency> ModuleDepends() => new List<IModuleDependency>()
    {
        new SharedModule<nogame.quests.HelloFishmonger.HelloFishmongerModule>()
    };


    /** A request quest runs (one at a time, plan D4). */
    public bool HasActiveQuest => _findQuest() != default;


    /**
     * Start the quest for an accepted request (logical thread). False if one already runs.
     * The factory takes the pending request before its first await, so no autosave can
     * slip in between.
     */
    public async Task<bool> StartAsync(PlayerRequest request)
    {
        if (request == null || HasActiveQuest) return false;
        _pending = request;
        try
        {
            await I.Get<engine.quest.QuestFactory>().TriggerQuest(RequestQuestRules.QuestId, true);
            return true;
        }
        catch (Exception e)
        {
            Error($"RequestQuestModule: could not start the request quest: {e}");
            _pending = null;
            return false;
        }
    }


    /** Taken by the quest factory; null if nothing is pending. */
    public PlayerRequest TakePending()
    {
        var p = _pending;
        _pending = null;
        return p;
    }


    /** The player gave up in the quest log (logical thread). */
    public void GiveUp()
    {
        var eQuest = _findQuest();
        if (eQuest == default || !eQuest.Has<engine.behave.components.Strategy>()) return;
        if (eQuest.Get<engine.behave.components.Strategy>().EntityStrategy is RequestQuestStrategy s) s.GiveUp();
    }


    private DefaultEcs.Entity _findQuest() =>
        _engine.GetEcsWorld().GetEntities().With<QuestInfo>().AsEnumerable()
            .FirstOrDefault(e => e.Get<QuestInfo>().QuestId == RequestQuestRules.QuestId);


    protected override void OnModuleDeactivate()
    {
        I.Get<engine.world.CreatorRegistry>().UnregisterCreator(QuestCreator);
    }


    protected override void OnModuleActivate()
    {
        QuestCreator = new RequestQuestCreator();
        I.Get<engine.world.CreatorRegistry>().RegisterCreator(QuestCreator);
    }
}
