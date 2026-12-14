using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using BepuPhysics;
using BepuPhysics.Collidables;
using engine;
using engine.gongzuo;
using engine.joyce;
using engine.joyce.components;
using engine.news;
using engine.physics;
using engine.world;

namespace nogame.modules.playerhover;

public class DriveCarCollisionsController : AController
{
    public override IEnumerable<IModuleDependency> ModuleDepends() => new List<IModuleDependency>()
    {
        new SharedModule<nogame.modules.AutoSave>(),
        new MyModule<nogame.modules.playerhover.UpdateEmissionContext>()
    };


    private Boom.ISoundAPI _aSound;
    
    private PlingPlayer _plingPlayer = new();
    
    private Boom.ISound _polyballSound;
    private Boom.ISound _soundCrash = null;

    private DefaultEcs.Entity _ePlayer;
    private Vector3 _v3Player;
    
    /**
     * KAR-572: for this long after the ship appears, its contacts cost no health and make no
     * crash: getting in should not hurt, whatever the new ship settles against.
     */
    public const float BoardingGraceSeconds = 1.5f;

    private float _graceLeft;

    /** The ship has just appeared (HoverModule, logical thread). */
    public void StartBoardingGrace()
    {
        lock (_lo) _graceLeft = BoardingGraceSeconds;
    }

    private bool _inGrace
    {
        get { lock (_lo) return _graceLeft > 0f; }
    }


    private static readonly engine.Dc _dcHealth = engine.Dc.Physics;

    /**
     * KAR-575: this instance serves the walking player (WalkModule's), not the ship. The walker's
     * body and hand report their contacts under the ship's event names, and every step onto a
     * pavement piece or a kerb cost 14 as if the ship had scraped a wall, walking into a parked
     * car 17 (measured: 1000 -> 927 in 14 s at the owner's spot). On foot a contact costs nothing,
     * makes no crash and no sound; picking up cubes and polytopes still counts. Damage on foot
     * comes only from an NPC's strike (S4b) and, since KAR-576, a moving car (CarHitsWalker).
     */
    public bool OnFoot { get; set; }


    private void _decreaseHealth(int less, engine.tale.KnockoutCause.Kind cause, ContactEvent cev)
    {
        // KAR-575: which body touched what - the walker, its hand or the ship - and where.
        if (engine.DebugFilter.Is(_dcHealth))
        {
            var ci = cev?.ContactInfo;
            engine.Logger.Trace(_dcHealth, $"DriveCarCollisionsController: health -{less} ({cause}): "
                + $"{ci?.PropertiesA?.Name ?? "(no properties)"} touched {ci?.PropertiesB?.Name ?? "a body without properties"}, "
                + $"player {(M<AutoSave>().GameState is { } gsNow ? (Vector3)gsNow.PlayerPosition : Vector3.Zero)}, depth {ci?.Depth:F3}, normal {ci?.ContactNormal}.");
        }

        nogame.modules.fight.KnockoutModule.NoteHit(new engine.tale.KnockoutCause.Hit(cause));
        lock (_lo)
        {
            var gameState = M<AutoSave>().GameState;
            gameState.Health = int.Max(0, gameState.Health - less);
        }
    }


    private void _playCollisionSound()
    {
        _soundCrash.Stop();
        _soundCrash.Volume = 0.1f;
        _soundCrash.Play();
    }


    private void _createCollisionParticles(ContactEvent cev)
    {
        _engine.QueueEntitySetupAction("carcollision", e =>
        {
            if (default == _ePlayer)
            {
                return;
            }
            
            var jFountainCubesInstanceDesc = InstanceDesc.CreateFromMatMesh(
                new MatMesh(
                    I.Get<ObjectRegistry<Material>>().Get("nogame.characters.polytope.materials.cube"),
                    engine.joyce.mesh.Tools.CreatePlaneMesh("carcrashfragments", new Vector2(0.1f,0.1f))
                ), 20f
            );
            Vector3 v3Pos;
            lock (_engine.Simulation)
            {
                v3Pos = _v3Player;
            }

            v3Pos += cev.ContactInfo.ContactOffset;
            e.Set(new engine.behave.components.ParticleEmitter()
            {
                Position = Vector3.Zero,
                ScalePerSec = 1f,
                RandomPos = Vector3.One,
                EmitterTimeToLive = 10,
                Velocity = 3f * cev.ContactInfo.ContactNormal,
                ParticleTimeToLive = 30,
                InstanceDesc = jFountainCubesInstanceDesc,
                RandomDirection = 0.5f,
                MaxDistance = 20f,
                CameraMask = 0x00000001,
            });
            e.Set(new engine.joyce.components.Transform3ToWorld()
                {
                    Matrix = Matrix4x4.CreateTranslation(v3Pos),
                    CameraMask = 0x00000001,
                    IsVisible = true
                }
            );

        });
    }
    

    private void _onAnonymousCollision(engine.news.Event ev)
    {
        if (_inGrace || OnFoot) return;
        var cev = ev as ContactEvent;
        _createCollisionParticles(cev);
        _playCollisionSound();
        _decreaseHealth(14, engine.tale.KnockoutCause.Kind.ShipWall, cev);
    }


    private void _onPolytopeCollision(engine.news.Event ev)
    {
        var cev = ev as ContactEvent;
        cev.ContactInfo.PropertiesB.Entity.Set(
            new engine.behave.components.Behavior(new nogame.cities.PolytopeVanishBehaviour() { Engine = _engine }));
        var gameState = M<AutoSave>().GameState;
        gameState.NumberPolytopes++;
        gameState.Health = 1000;

        _polyballSound.Stop();
        _polyballSound.Play();
    }


    private void _onCubeCollision(engine.news.Event ev)
    {
        var cev = ev as ContactEvent;
        _createCollisionParticles(cev);

        cev.ContactInfo.PropertiesB.Entity.Set(
            new engine.behave.components.Behavior(new nogame.characters.cubes.CubeVanishBehavior()
                { Engine = _engine }));

        _plingPlayer.PlayPling();
        _plingPlayer.Next();

        var gameState = M<AutoSave>().GameState;
        gameState.NumberCubes++;
    }


    /**
     * KAR-576: how fast a car moves (m/s). A driving traffic car is kinematic and its body's
     * velocity says nothing (measured: 137 cars, all 0.0 m/s): it moves at its navigator's speed,
     * 30-50+ km/h, and does not stop. A wrecked one is dynamic, and its body's velocity is real.
     */
    public static float SpeedOf(engine.Engine engine, DefaultEcs.Entity car)
    {
        if (car == default || !car.IsAlive) return 0f;
        if (car.Has<engine.behave.components.Behavior>()
            && car.Get<engine.behave.components.Behavior>().Provider is builtin.tools.SimpleNavigationBehavior { Navigator: { } nav })
            return nav.Speed;
        if (!car.Has<engine.physics.components.Body>()) return 0f;
        lock (engine.Simulation)
        {
            var pref = car.Get<engine.physics.components.Body>().Reference;
            return pref.Exists ? pref.Velocity.Linear.Length() : 0f;
        }
    }


    private void _onCarCollision(engine.news.Event ev)
    {
        if (_inGrace) return;
        var cev = ev as ContactEvent;
        if (OnFoot)
        {
            /*
             * KAR-576: a moving car hitting the walker costs health (owner); walking into one that
             * stands - a wreck - costs nothing.
             */
            float speed = SpeedOf(_engine, cev?.ContactInfo?.PropertiesB?.Entity ?? default);
            int less = CarHitsWalker.DamageAt(speed);
            engine.Logger.Trace(_dcHealth, $"DriveCarCollisionsController: a car at {speed:F1} m/s touched the walker: {(less > 0 ? $"a hit, -{less}" : "walked into, free")}.");
            if (less == 0) return;
            _createCollisionParticles(cev);
            _playCollisionSound();
            _decreaseHealth(less, engine.tale.KnockoutCause.Kind.CarHitWalker, cev);
            return;
        }
        _createCollisionParticles(cev);

        var other = cev.ContactInfo.PropertiesB;

        _playCollisionSound();
        
        // TXWTODO: This shall be dependent on the person you are in the moment.
        _decreaseHealth(17, engine.tale.KnockoutCause.Kind.ShipCar, cev);
    }
    
    
    private void _onCitizenCollision(engine.news.Event ev)
    {
        if (_inGrace || OnFoot) return;
        var cev = ev as ContactEvent;
        // _createCollisionParticles(cev);

        var other = cev.ContactInfo.PropertiesB;

        _playCollisionSound();
        
        // TXWTODO: This shall be dependent on the person you are in the moment.
        _decreaseHealth(2, engine.tale.KnockoutCause.Kind.ShipPedestrian, cev);
    }
    
    
    private void _onPlayerEntityChanged(DefaultEcs.Entity entity)
    {
        bool isChanged = false;
        lock (_lo)
        {
            if (_ePlayer != entity)
            {
                _ePlayer = entity;
                isChanged = true;
            }
        }
    }

    
    protected override void OnLogicalFrame(object? sender, float dt)
    {
        lock (_lo)
        {
            if (_graceLeft > 0f) _graceLeft -= dt;
        }

        if (_ePlayer == default)
        {
            return;
        }

        if (_ePlayer.Has<Transform3ToWorld>())
        {
            ref var cTransform3ToWorld = ref _ePlayer.Get<Transform3ToWorld>();
            _v3Player = cTransform3ToWorld.Matrix.Translation;
        }
    }

    
    public override void Dispose()
    {
        _soundCrash.Dispose();
        _soundCrash = null;
    }


    protected override void OnModuleDeactivate()
    {
        _engine.Player.RemoveOnChange(_onPlayerEntityChanged);
    }


    private async Task _setupModule()
    {
        _aSound = I.Get<Boom.ISoundAPI>();
        if (null == _soundCrash)
        {
            _soundCrash = _aSound.FindSound($"car-collision.ogg");
        }

        {
            _polyballSound = _aSound.FindSound("polyball.ogg");
            _polyballSound.Volume = 0.03f;
        }
    }


    protected override void OnModuleActivate()
    {
        Subscribe(HoverBehavior.PLAYER_COLLISION_ANONYMOUS, _onAnonymousCollision);
        Subscribe(HoverBehavior.PLAYER_COLLISION_CUBE, _onCubeCollision);
        Subscribe(HoverBehavior.PLAYER_COLLISION_CAR3, _onCarCollision);
        Subscribe(HoverBehavior.PLAYER_COLLISION_CITIZEN, _onCitizenCollision);
        Subscribe(HoverBehavior.PLAYER_COLLISION_POLYTOPE, _onPolytopeCollision);
        
        _engine.Camera.AddNowOnChange(_onPlayerEntityChanged);
        
        _engine.Run(_setupModule);
    }
}