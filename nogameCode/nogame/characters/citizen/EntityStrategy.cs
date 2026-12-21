using builtin.tools;
using engine;
using engine.behave;
using engine.behave.strategies;
using engine.news;
using engine.world;
using static engine.Logger;

namespace nogame.characters.citizen;


/**
 * Strategy for citizen entities.
 *
 * Uses two sub-strategies: WalkStrategy and RecoverStrategy.
 */
public class EntityStrategy : AOneOfStrategy
{
    private readonly RandomSource _rnd;
    
    private readonly builtin.tools.SegmentNavigator _walkNavigator;

    private readonly PositionDescription _startPositionDescription;
    private PositionDescription _lastPositionDescription;

    private readonly CharacterModelDescription _cmd;
    public CharacterState CharacterState { get; set; }
    
    /**
     * The path used by sub-ordinate behaviors to publish
     * and by sub-ordinate strategies to subscribe to a collision.
     */
    static public string CrashEventPath(in DefaultEcs.Entity e) =>
        $"@{e.ToString()}/nogame.characters.citizen.onCrash";

    static public string HitEventPath(in DefaultEcs.Entity e) =>
        $"@{e.ToString()}/nogame.characters.citizen.onHit";

    /** TALE S4b (KAR-541): the NPC is to confront the player - a grudge on a later meeting. */
    static public string ConfrontEventPath(in DefaultEcs.Entity e) =>
        $"@{e.ToString()}/nogame.characters.citizen.onConfront";

    /** TALE S2b-d: the NPC's schedule has a pending interrupt (TaleEntityStrategy). */
    static public string InterruptEventPath(in DefaultEcs.Entity e) =>
        $"@{e.ToString()}/nogame.characters.citizen.onInterrupt";

    /**
     * Soft push: the player's body contacted the NPC. Subscribed by
     * walking behaviors to apply a brief lateral offset to their navigator.
     * Does not trigger a strategy transition.
     */
    static public string BumpEventPath(in DefaultEcs.Entity e) =>
        $"@{e.ToString()}/nogame.characters.citizen.onBump";


    /**
     * I was hit by a vehicle
     */
    private void _onCrashEvent(Event ev)
    {
        /*
         * If we are not already in recover, transition to recover.
         */
        TriggerStrategy("recover");
    }


    /**
     * I was hit by a weapon
     */
    private void _onHitEvent(Event ev)
    {
        /*
         * When I was hit by a weapon, flee, if you can.
         * So flee, if you are not recovering and not already fleeing.
         */
        var activeStrategy = GetActiveStrategy();

        if (activeStrategy != Strategies["recover"])
        {
            TriggerStrategy("flee");
        }
    }
    
    
    /**
     * Flee gives up: walk on. Recover gives up: KAR-611 (owner) - a vehicle kills, so the citizen
     * does not get up; its body has lain RecoverStrategy's time and is removed. Ambient citizens are
     * anonymous: the spawner keeps the street populated with new ones.
     */
    public override void GiveUpStrategy(IStrategyPart strategy)
    {
        if (strategy == Strategies["walk"])
        {
            Warning("We should not receive a give up walk");
        }
        else if (strategy == Strategies["recover"])
        {
            if (_entity.IsAlive)
            {
                Trace("citizen killed by a vehicle; its body is removed.");
                I.Get<Engine>().AddDoomedEntity(_entity);
            }
        }
        else if (strategy == Strategies["flee"])
        {
            _lastPositionDescription = _walkNavigator.Position;
            TriggerStrategy("walk");
            _walkNavigator.Position = _lastPositionDescription;
        }
    }

    
    /**
     * Any character begins to walk.
     */
    public override string GetStartStrategy()
    {
        return "walk";
    }

    
    private SegmentNavigator? _createWalkNavigator()
    {
        /*
         * Create the route. The route always is around a quarter.
         */
        var segmentRoute = new QuarterLoopRouteGenerator()
        {
            ClusterDesc = _startPositionDescription.ClusterDesc, 
            Quarter = _startPositionDescription.Quarter
        }.GenerateRoute();

        /*
         * Create a segment navigator that will use the route.
         */
        SegmentNavigator navigator = new SegmentNavigator()
        {
            SegmentRoute = segmentRoute,
            Position = _startPositionDescription,
        };
        
        return navigator;
    }


    #region IStrategyPart
    
    /**
     * Remove walk behavior and clean up.
     */
    public override void OnExit()
    {
        var sm = I.Get<SubscriptionManager>();
        sm.Unsubscribe(EntityStrategy.CrashEventPath(_entity), _onCrashEvent);
        sm.Unsubscribe(EntityStrategy.HitEventPath(_entity), _onHitEvent);
        base.OnExit();
    }

    
    /**
     * Add walk behavior and initialize.
     */
    public override void OnEnter()
    {
        base.OnEnter();
        var sm = I.Get<SubscriptionManager>();
        sm.Subscribe(EntityStrategy.CrashEventPath(_entity), _onCrashEvent);
        sm.Subscribe(EntityStrategy.HitEventPath(_entity), _onHitEvent);
    }
    
    #endregion
    
    
    #region IEntityStrategy
    /*
     * Nothing to override
     */
    #endregion


    private EntityStrategy(RandomSource rnd,
        CharacterModelDescription cmd,
        PositionDescription pod,
        CharacterState chd)
    {
        _rnd = rnd;
        _cmd = cmd;
        _startPositionDescription = pod;
        CharacterState = chd;

        _walkNavigator = _createWalkNavigator();

        Strategies = new()
        {
            {
                "flee", new FleeStrategy()
                {
                    Controller = this,
                    CharacterModelDescription = cmd, CharacterState = CharacterState,
                    Navigator = _walkNavigator
                }
            },
            {
                "recover", new RecoverStrategy()
                {
                    Controller = this,
                    CharacterModelDescription = cmd, CharacterState = CharacterState
                }
            },
            {
                "walk", new WalkStrategy()
                {
                    Controller = this,
                    CharacterModelDescription = cmd, CharacterState = CharacterState,
                    Navigator = _walkNavigator
                }
            }
        };
    }



    static public void _chooseStartPosition(
        builtin.tools.RandomSource rnd, Fragment worldFragment, ClusterDesc clusterDesc,
        out PositionDescription pod)
    {
        PlacementContext pc = new()
        {
            CurrentFragment = worldFragment,
            CurrentCluster = clusterDesc
        };

        PlacementDescription plad = new()
        {
            ReferenceObject = PlacementDescription.Reference.StreetPoint,
            WhichFragment = PlacementDescription.FragmentSelection.CurrentFragment,
            WhichCluster = PlacementDescription.ClusterSelection.CurrentCluster,
            WhichQuarter = PlacementDescription.QuarterSelection.AnyQuarter
        };

        bool isPlaced = I.Get<Placer>().TryPlacing(rnd, pc, plad, out pod);
        if (!isPlaced) return;

        pod.QuarterDelimPos = rnd.GetFloat();
    }
    

    
    /**
     * Factory method to try to establish this strategy.
     */
    public static bool TryCreate(
        RandomSource rnd,
        ClusterDesc clusterDesc,
        Fragment worldFragment,
        CharacterModelDescription cmd,
        out EntityStrategy entityStrategy)
    {
        /*
         * Try to come up with an entity strategy for an entity at that location.
         */
        _chooseStartPosition(rnd, worldFragment, clusterDesc, out var pod);
        if (pod == null)
        {
            entityStrategy = null;
            return false;
        }

        /*
         * Now define, who we are, including, how fast we walk.
         */
        CharacterState chd = new()
        {
            BasicSpeed = (4f + rnd.GetFloat() * 3f) / 3.6f,
        };

        /*
         * Pass all that to the strategy ctor.
         */
        entityStrategy = new(rnd, cmd, pod, chd);

        return true;
    }


    /**
     * Factory method that creates a strategy at a pre-determined position.
     * Skips _chooseStartPosition and uses the given PositionDescription directly.
     */
    public static bool TryCreateAt(
        RandomSource rnd,
        PositionDescription pod,
        CharacterModelDescription cmd,
        out EntityStrategy entityStrategy)
    {
        if (pod == null)
        {
            entityStrategy = null;
            return false;
        }

        CharacterState chd = new()
        {
            BasicSpeed = (4f + rnd.GetFloat() * 3f) / 3.6f,
        };

        entityStrategy = new(rnd, cmd, pod, chd);
        return true;
    }
}