using System.Collections.Generic;
using engine;
using nogame.world;

namespace nogame.modules;

public class GameSetup : AModule
{
    public override IEnumerable<IModuleDependency> ModuleDepends() => new List<IModuleDependency>()
    {
        /*
         * Modules to populate the world after world-building.
         */
        new MyModule<DropCoinModule>(),
        new SharedModule<nogame.quests.Taxi.TaxiNpcSpawnerModule>(),
    };


    /**
     * KAR-537: every creator a saved quest may name, before AutoSave loads a game. The fishmonger
     * and request quest modules activate with the root scene - after loading had begun, so a saved
     * request quest named a creator that did not exist yet and the game died.
     */
    protected override void OnModuleActivate()
    {
        var creators = I.Get<engine.world.CreatorRegistry>();
        creators.Ensure<nogame.quests.Taxi.TaxiQuestCreator>();
        creators.Ensure<nogame.quests.HelloFishmonger.HelloFishmongerQuestCreator>();
        creators.Ensure<nogame.quests.Request.RequestQuestCreator>();
    }
}