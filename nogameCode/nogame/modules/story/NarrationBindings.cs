using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using builtin.tools;
using DefaultEcs;
using engine;
using engine.joyce;
using engine.joyce.components;
using engine.narration;
using engine.physics;
using engine.quest;
using engine.streets;
using engine.world;
using engine.world.components;
using nogame.characters.car3;
using nogame.cities;
using static engine.Logger;
using Behavior = engine.behave.components.Behavior;

namespace nogame.modules.story;


/// <summary>
/// Registers game-specific functions and event handlers with the NarrationManager.
/// Called during module activation to wire up quest triggers, inventory lookups, etc.
/// </summary>
public static class NarrationBindings
{
    private static readonly object _lo = new();
    private static Dictionary<string, object> _narrationProps = new();


    /// <summary>
    /// Returns a snapshot of all props set by narration events (for saving).
    /// </summary>
    public static Dictionary<string, object> GetNarrationProps()
    {
        lock (_lo)
        {
            return new Dictionary<string, object>(_narrationProps);
        }
    }


    /// <summary>
    /// Restores narration props from a saved dictionary. Calls Props.Set() for each
    /// and populates the tracking dictionary.
    /// </summary>
    public static void RestoreNarrationProps(Dictionary<string, object> props)
    {
        lock (_lo)
        {
            _narrationProps = new Dictionary<string, object>(props);
        }

        foreach (var kvp in props)
        {
            Props.Set(kvp.Key, kvp.Value);
        }
    }


    /// <summary>
    /// Clears all tracked narration props (for new game).
    /// </summary>
    public static void ClearNarrationProps()
    {
        lock (_lo)
        {
            _narrationProps.Clear();
        }
    }


    private static void _registerQuestFactories(QuestFactory questFactory)
    {
        questFactory.RegisterQuest("nogame.quests.VisitAgentTwelve.Quest",
            async (engine, eQuest) =>
            {
                var targetPos =
                    await nogame.quests.VisitAgentTwelve.VisitAgentTwelveStrategy
                        .ComputeTargetLocationAsync(engine);

                await engine.TaskMainThread(() =>
                {
                    eQuest.Set(new engine.quest.components.QuestInfo
                    {
                        QuestId = "nogame.quests.VisitAgentTwelve.Quest",
                        Title = "Come to the location.",
                        ShortDescription = "Try to find the marker on the map and reach it.",
                        LongDescription =
                            "Every journey starts with the first step. Reach for the third step" +
                            " to make it an experience."
                    });

                    eQuest.Set(new engine.behave.components.Strategy(
                        new nogame.quests.VisitAgentTwelve.VisitAgentTwelveStrategy(targetPos)));
                });
            });

        questFactory.RegisterQuest(nogame.quests.HelloFishmonger.HelloFishmongerQuestCreator.QuestId,
            async (engine, eQuest) =>
            {
                var mcp = nogame.quests.HelloFishmonger.FishmongerCar.ModelParams();
                var model = await nogame.quests.HelloFishmonger.FishmongerCar.LoadModelAsync(mcp);

                await engine.TaskMainThread(() =>
                {
                    float minDist = 100f;
                    float minDist2 = minDist * minDist;

                    var clusterDesc = I.Get<ClusterList>().GetClusterAt(Vector3.Zero);
                    Vector3 v3Cluster = clusterDesc.Pos;
                    var listStreetPoints = clusterDesc.StrokeStore().GetStreetPoints();
                    engine.Player.TryGet(out var ePlayer);

                    StreetPoint? spStart = listStreetPoints.FirstOrDefault(
                        sp =>
                            (sp.Pos3 with { Y = 0f } - ePlayer.Get<Transform3ToWorld>().Matrix.Translation with { Y = 0 })
                            .LengthSquared() >= minDist2
                            && I.Get<MetaGen>().Loader.TryGetFragment(
                                Fragment.PosToIndex3(sp.Pos3 + v3Cluster), out _));
                    if (null == spStart)
                    {
                        spStart = listStreetPoints.First();
                    }

                    I.Get<MetaGen>().Loader.TryGetFragment(
                        Fragment.PosToIndex3(spStart.Pos3 + v3Cluster), out var worldFragment);

                    var eCarEntity = nogame.quests.HelloFishmonger.FishmongerCar.CreateLT(
                        engine, model, mcp, clusterDesc, worldFragment, spStart);

                    eQuest.Set(new engine.quest.components.QuestInfo
                    {
                        QuestId = nogame.quests.HelloFishmonger.HelloFishmongerQuestCreator.QuestId,
                        Title = "Trail the car.",
                        ShortDescription =
                            "The car quickly is departing. Follow it to its target!",
                        LongDescription = "Isn't this a chase again?"
                    });

                    /*
                     * KAR-475: the quest is what is saved, by its creator; the car is made
                     * again from it on load and carries no Creator of its own.
                     */
                    var hfModule = (nogame.quests.HelloFishmonger.HelloFishmongerModule)
                        I.Get<ModuleFactory>().FindModule(typeof(nogame.quests.HelloFishmonger.HelloFishmongerModule), false);
                    eQuest.Set(new engine.world.components.Creator(
                        I.Get<engine.world.CreatorRegistry>().FindCreatorId(hfModule.QuestCreator)));

                    eQuest.Set(new engine.behave.components.Strategy(
                        new nogame.quests.HelloFishmonger.HelloFishmongerStrategy(eCarEntity)));
                });
            });

        /*
         * TALE S3-c (KAR-506): a request an NPC made of the player (food delivery, a lift).
         * The accepted PlayerRequest waits in RequestQuestModule; take it before any await.
         */
        questFactory.RegisterQuest(nogame.quests.Request.RequestQuestRules.QuestId,
            async (engine, eQuest) =>
            {
                var module = (nogame.quests.Request.RequestQuestModule)
                    I.Get<ModuleFactory>().FindModule(typeof(nogame.quests.Request.RequestQuestModule), false);
                var request = module?.TakePending();
                if (request == null)
                {
                    Warning("NarrationBindings: request quest triggered without an accepted request.");
                    return;
                }

                await engine.TaskMainThread(() =>
                {
                    // KAR-527: a lift starts with the requester riding along.
                    bool isLift = false;
                    try
                    {
                        isLift = I.Get<engine.tale.TaleManager>().PlayerRequests.Registry.Get(request.Type)?.Quest == "lift";
                    }
                    catch (Exception) { /* no TALE: an ordinary request */ }
                    var data = nogame.quests.Request.RequestQuestData.From(request, isLift);
                    eQuest.Set(new engine.quest.components.QuestInfo
                    {
                        QuestId = nogame.quests.Request.RequestQuestRules.QuestId,
                        Title = nogame.quests.Request.RequestQuestRules.TitleOf(request.Type),
                        ShortDescription = nogame.quests.Request.RequestQuestRules.DescriptionOf(request.Type),
                        LongDescription = nogame.quests.Request.RequestQuestRules.DescriptionOf(request.Type)
                    });
                    eQuest.Set(data);
                    eQuest.Set(new engine.world.components.Creator(
                        I.Get<engine.world.CreatorRegistry>().FindCreatorId(module.QuestCreator)));
                    eQuest.Set(new engine.behave.components.Strategy(
                        new nogame.quests.Request.RequestQuestStrategy(data)));
                });
            });

        questFactory.RegisterQuest("nogame.quests.Taxi.Quest",
            async (engine, eQuest) =>
            {
                Vector3 v3Player = Vector3.Zero;
                if (engine.Player.TryGet(out var ePlayer)
                    && ePlayer.Has<engine.joyce.components.Transform3ToWorld>())
                {
                    v3Player = ePlayer.Get<engine.joyce.components.Transform3ToWorld>().Matrix.Translation;
                }

                var clusterDesc = I.Get<ClusterList>().GetClusterAt(v3Player);

                var pc = new PlacementContext()
                {
                    CurrentCluster = clusterDesc,
                    CurrentPosition = v3Player
                };
                var plad = new PlacementDescription()
                {
                    ReferenceObject = PlacementDescription.Reference.StreetPoint,
                    WhichFragment = PlacementDescription.FragmentSelection.AnyFragment,
                    WhichCluster = PlacementDescription.ClusterSelection.CurrentCluster,
                    WhichQuarter = PlacementDescription.QuarterSelection.AnyQuarter,
                    MinDistance = 100f,
                    MaxDistance = 300f,
                    MaxAttempts = 20
                };

                if (!I.Get<Placer>().TryPlacing(new RandomSource("taxi-dest"), pc, plad, out var destPod))
                {
                    Warning("NarrationBindings: Unable to place taxi destination.");
                    return;
                }

                await engine.TaskMainThread(() =>
                {
                    eQuest.Set(new engine.quest.components.QuestInfo
                    {
                        QuestId = "nogame.quests.Taxi.Quest",
                        Title = "Taxi",
                        ShortDescription = "Shuttle a passenger to their destination",
                        LongDescription = "Drive the passenger to their target location."
                    });

                    // TALE S1-g: the fare grows with the distance; a TALE NPC at the pickup is the passenger.
                    bool hasPassenger = nogame.quests.Taxi.TaxiFare.TryFindPassenger(v3Player, out int passengerId);
                    eQuest.Set(new nogame.quests.Taxi.TaxiQuestData
                    {
                        GuestPosition = Vector3.Zero,
                        DestinationPosition = destPod.Position,
                        Phase = 1,
                        FareDistance = nogame.quests.Taxi.TaxiFare.DistanceOf(v3Player, destPod.Position),
                        HasPassengerNpc = hasPassenger,
                        PassengerNpcId = passengerId
                    });

                    var spawnerModule = (nogame.quests.Taxi.TaxiNpcSpawnerModule)
                        I.Get<ModuleFactory>().FindModule(typeof(nogame.quests.Taxi.TaxiNpcSpawnerModule), false);
                    eQuest.Set(new engine.world.components.Creator(
                        I.Get<engine.world.CreatorRegistry>().FindCreatorId(spawnerModule.TaxiQuestCreator)));

                    eQuest.Set(new engine.behave.components.Strategy(
                        new nogame.quests.Taxi.TaxiQuestStrategy(Vector3.Zero, destPod.Position, "driving")));
                });
            });
    }


    public static void Register(NarrationManager manager)
    {
        var questFactory = I.Get<QuestFactory>();
        _registerQuestFactories(questFactory);

        // Ensure SatnavService is created early so it can subscribe to quest events
        // before any quests are triggered.
        I.Get<engine.quest.ISatnavService>();

        // Quest triggering: used in narration event descriptors like
        // { "type": "quest.trigger", "quest": "nogame.quests.VisitAgentTwelve.Quest" }
        manager.RegisterEventHandler("quest.trigger", async (desc) =>
        {
            if (desc.Params.TryGetValue("quest", out var questNameObj))
            {
                string questName = questNameObj.ToString();
                try
                {
                    await questFactory.TriggerQuest(questName, true);
                }
                catch (Exception e)
                {
                    Warning($"NarrationBindings: quest.trigger failed for '{questName}': {e.Message}");
                }
            }
        });

        // Property set: used in narration events like
        // { "type": "props.set", "key": "someProp", "value": "someValue" }
        manager.RegisterEventHandler("props.set", async (desc) =>
        {
            if (desc.Params.TryGetValue("key", out var keyObj) && desc.Params.TryGetValue("value", out var valueObj))
            {
                string key = keyObj.ToString();
                Props.Set(key, valueObj);
                lock (_lo)
                {
                    _narrationProps[key] = valueObj;
                }
            }

            await Task.CompletedTask;
        });

        // Register interpolation functions available in narration text as {func.propValue(key)}
        manager.RegisterFunction("propValue", (args) =>
        {
            if (args.Length > 0)
            {
                var val = Props.Get(args[0], "");
                return val?.ToString() ?? "";
            }

            return "";
        });

        // Phase C3: NPC mood/state helper functions
        manager.RegisterFunction("npcMood", (args) =>
        {
            var anger   = (float)(object)Props.Get("npc.anger",   0.5f);
            var hunger  = (float)(object)Props.Get("npc.hunger",  0.5f);
            var fatigue = (float)(object)Props.Get("npc.fatigue", 0.5f);
            var wealth  = (float)(object)Props.Get("npc.wealth",  0.5f);

            return engine.tale.NpcMoodText.Mood(anger, hunger, fatigue, wealth);
        });

        manager.RegisterFunction("npcWealthLabel", (args) =>
        {
            var wealth = (float)(object)Props.Get("npc.wealth", 0.5f);
            return engine.tale.NpcMoodText.WealthLabel(wealth);
        });

        manager.RegisterFunction("npcRole", (args) =>
        {
            return Props.Get("npc.role", "unknown")?.ToString() ?? "unknown";
        });

        // Phase E5: faction helpers. Type is "none" for ungrouped NPCs, so
        // scripts can route on func.npcGroupType() directly.
        manager.RegisterFunction("npcGroupType", (args) =>
        {
            return Props.Get("npc.group_type", "none")?.ToString() ?? "none";
        });

        manager.RegisterFunction("npcGroupName", (args) =>
        {
            return Props.Get("npc.group_name", "")?.ToString() ?? "";
        });
    }
}
