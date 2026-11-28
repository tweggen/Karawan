using System;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using DefaultEcs;
using engine;
using engine.quest;
using engine.world;
using static engine.Logger;

namespace nogame.quests.Request;

/**
 * TALE S3-c: rebuilds a request quest from its saved RequestQuestData; the phase is kept in
 * the data as the quest advances, so saving needs nothing more.
 */
public class RequestQuestCreator : ICreator
{
    public async Task<Action> SetupEntityFrom(Entity eLoaded, JsonElement je)
    {
        return () =>
        {
            if (!eLoaded.Has<RequestQuestData>())
            {
                Warning("RequestQuestCreator: entity missing RequestQuestData, cannot restore quest.");
                return;
            }
            eLoaded.Set(new engine.behave.components.Strategy(new RequestQuestStrategy(eLoaded.Get<RequestQuestData>())));
            I.Get<engine.news.EventQueue>().Push(new QuestTriggeredEvent(RequestQuestRules.QuestId));
        };
    }


    public void SaveEntityTo(Entity eLoader, out JsonNode jn)
    {
        jn = new JsonObject();
    }
}
