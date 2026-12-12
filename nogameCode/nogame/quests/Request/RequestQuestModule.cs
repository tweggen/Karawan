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


    /** S5-e3 (KAR-565): the NPC the running quest follows (a fight's target), or -1. */
    public int ActiveTargetNpcId
    {
        get
        {
            var e = _findQuest();
            return e != default && e.Has<RequestQuestData>() && e.Get<RequestQuestData>().HasTarget
                ? e.Get<RequestQuestData>().TargetNpcId : -1;
        }
    }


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


    /*
     * KAR-527: a held NPC whose quest is gone - lost to a bug, or a save with the NPC's flag but
     * not its quest - would never come back. Not checked at once: on load TALE registers schedules
     * while the quest is restored, and for a moment a legitimate hold has no quest. Released where
     * it is once it has been without a quest for OrphanSeconds of real time.
     */
    public const float OrphanSeconds = 10f;
    private readonly Dictionary<int, float> _orphanFor = new();
    private float _sinceOrphanCheck;


    /* KAR-531: holds and releases as events for test scripts; TaleManager may come after us. */
    private static void _subscribeTaleEvents() => RequestQuestEvents.EnsureReporting(I.TryGet<engine.tale.TaleManager>());


    private void _checkOrphans(object sender, float dt)
    {
        _subscribeTaleEvents();
        _sinceOrphanCheck += dt;
        if (_sinceOrphanCheck < 1f) return;
        float elapsed = _sinceOrphanCheck;
        _sinceOrphanCheck = 0f;

        engine.tale.TaleManager tm;
        try { tm = I.Get<engine.tale.TaleManager>(); }
        catch { return; }
        var held = tm.HeldNpcIds;
        if (held.Count == 0)
        {
            _orphanFor.Clear();
            return;
        }

        var eQuest = _findQuest();
        int questRequester = eQuest != default && eQuest.Has<RequestQuestData>() ? eQuest.Get<RequestQuestData>().RequesterId : int.MinValue;
        foreach (int id in held)
        {
            if (id == questRequester || PassengerHandover.IsInProgress(id))
            {
                _orphanFor.Remove(id);
                continue;
            }
            float t = _orphanFor.GetValueOrDefault(id) + elapsed;
            _orphanFor[id] = t;
            if (t < OrphanSeconds) continue;
            _orphanFor.Remove(id);
            var npc = tm.GetSchedule(id);
            Warning($"RequestQuestModule: NPC {id} was held with no request quest for {t:F0} s; releasing it where it is.");
            tm.ReleaseFromPlayer(id, -1, npc?.CurrentWorldPosition ?? System.Numerics.Vector3.Zero,
                nogame.modules.tale.TaleNarrationBindings.GameNow());
        }
        foreach (int gone in _orphanFor.Keys.Where(k => !held.Contains(k)).ToList()) _orphanFor.Remove(gone);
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
        _engine.OnLogicalFrame -= _checkOrphans;
    }


    protected override void OnModuleActivate()
    {
        // KAR-537: registered by GameSetup before any load; stays registered.
        QuestCreator = I.Get<engine.world.CreatorRegistry>().Ensure<RequestQuestCreator>();
        _engine.OnLogicalFrame += _checkOrphans;
    }
}
