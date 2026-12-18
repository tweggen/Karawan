using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using BepuPhysics.Collidables;
using engine;
using engine.joyce;
using engine.joyce.components;
using engine.news;
using engine.physics;
using engine.world;
using nogame.characters;
using static engine.Logger;

namespace nogame.modules.playerhover;

/**
 * Walk is a kinematic physical object, so this one controls the position
 * as opposed to controlling the velocity or giving impulse to a dynamic
 * physical object.
 */
public class WalkController : AController, IInputPart
{
    private static readonly engine.Dc _dc = engine.Dc.Input;

    public static float MY_Z_ORDER = 25f;

    public override IEnumerable<IModuleDependency> ModuleDepends() => new List<IModuleDependency>()
    {
        new SharedModule<nogame.modules.AutoSave>()
    };


    private DefaultEcs.Entity _eTarget;

    public DefaultEcs.Entity Target
    {
        get => _eTarget;
        set => _eTarget = value;
    }


    private float _massTarget;

    public float MassTarget
    {
        get => _massTarget;
        set => _massTarget = value;
    }


    public Vector3 StartPosition { get; set; }
    public Quaternion StartOrientation { get; set; }
    
    public required uint CameraMask { get; set; }

    /**
     * The right-hand entity carrying the punch collider. May be default if
     * the player was created without CreateRightHand, in which case the
     * arm-toggle code does nothing.
     */
    public DefaultEcs.Entity RightHandEntity { get; set; }

    private DefaultEcs.Entity _eCamera = default;

    enum CharacterAnimState
    {
        Unset,
        Idle,
        Walking,
        Running,
        Jumping,
        PunchingRight,
        PunchingLeft,
        Dodging,
        Blocking
    }
    
    
    /**
     * The vertical impulse we have. Increased by gravitation, if not on ground.
     */
    private float _verticalImpulse = 0f;


    enum JumpState
    {
        Grounded,
        Starting,
        InJump,
    }

    private JumpState _jumpState = JumpState.Grounded;


    enum AttackState
    {
        Peaceful,
        Attacking,
    }

    enum AttackHand
    {
        RightHand,
        LeftHand
    }
    
    
    private AttackState _attackState = AttackState.Peaceful;
    private uint _lastAttackFrame = 0;
    private AttackHand _lastAttackHand = AttackHand.RightHand;
    
    
    private CharacterAnimState _characterAnimState = CharacterAnimState.Idle;
    
    private void _onCameraEntityChanged(DefaultEcs.Entity entity)
    {
        bool isChanged = false;
        lock (_lo)
        {
            if (_eCamera != entity)
            {
                _eCamera = entity;
                isChanged = true;
            }
        }
    }


    /**
     * Toggle the right-hand collider's solid layer mask. Armed = PlayerMelee
     * (NPCs read this as AnyWeapon and flee). Disarmed = 0 (no solid layer
     * presence; NPC OnCollision filters ignore it).
     */
    /** TALE S4b (KAR-546): pushed when the walking player throws a punch; code: the punch number. */
    public const string PunchEvent = nogame.characters.citizen.ConfrontEvents.PlayerPunch;
    private int _punchNumber;


    private void _setHandArmed(bool armed)
    {
        if (RightHandEntity == default || !RightHandEntity.IsAlive) return;
        if (!RightHandEntity.Has<engine.physics.components.Body>()) return;
        var po = RightHandEntity.Get<engine.physics.components.Body>().PhysicsObject;
        if (po?.CollisionProperties == null) return;
        po.CollisionProperties.SolidLayerMask =
            armed ? CollisionProperties.Layers.PlayerMelee : 0;
    }
    
    public CharacterModelDescription CharacterModelDescription { get; set; }

    private bool _jumpTriggered = false;

    /*
     * KAR-601 (combat C2, owner E2): the run control runs when held and dodges when tapped. The
     * dash keeps the direction it started in; PlayerGuard tells an NPC strike about it.
     */
    private readonly nogame.modules.fight.RunTap _runTap = new();
    private readonly nogame.modules.fight.Dodge _dodge = new();
    private bool _isDodgeTriggered = false;
    private Vector3 _vuDodge = Vector3.Zero;
    private bool _dodgeTurns = false;
    private int _dodgeNumber;

    /*
     * KAR-602 (combat C3, owner E3): block while the block control (right mouse button) or, on
     * foot, the left trigger is held - the trigger stays bound to brake, so it is read here.
     */
    private readonly nogame.modules.fight.BlockGuard _guard = new();
    private readonly nogame.modules.fight.HeldTrigger _blockTrigger = new();
    private bool _isBlockButtonHeld = false;

    /** KAR-602: the binding action that blocks on foot (nogame.bindings.json: right mouse button). */
    public const string BlockAction = nogame.modules.fight.CombatTouch.BlockAction;

    /** KAR-604: the action the dodge touch button pushes - a dodge on its press, the touch twin of a tap on run. */
    public const string DodgeAction = nogame.modules.fight.CombatTouch.DodgeAction;

    /*
     * KAR-603 (combat C4, owner E4): lock-on (the middle mouse button, or a right-stick click,
     * which InputController turns into the `lockon` action). While locked, steering is relative to
     * the target and the player faces it.
     */
    private readonly nogame.modules.fight.LockOn _lockOn = new();
    private bool _isLockOnTriggered = false;
    private int _reportedLockTarget = -1;

    /*
     * KAR-604 (combat C5): on touch the lock is automatic - the first attacker is locked - and a tap
     * on another participant switches to it (WalkTouchButton hands the tap over).
     */
    private bool _isTouchLockOn = false;
    public const string LockOnAction = builtin.controllers.InputController.LockOnAction;

    /** KAR-603: pushed when the lock changes; code: the locked NPC id, or "off". */
    public const string LockOnEvent = nogame.characters.citizen.ConfrontEvents.PlayerLockOn;
    private bool _isFireTriggered = false;

    /** KAR-586: the binding action that punches on foot (nogame.bindings.json: left mouse button, RB). */
    public const string AttackAction = nogame.modules.fight.CombatTouch.AttackAction;

    /** KAR-593: the binding action that drinks a flask on foot (nogame.bindings.json: R, B). */
    public const string DrinkAction = "drink";

    /** Set by the press, kept until the next logical frame takes it - a quick tap is never lost. */
    private bool _isDrinkTriggered = false;

    /** KAR-560: a rise above this in one logical frame (metres) is reported - a jump starts at 0.1 m. */
    private const float MaxRisePerFrame = 5f;

    private bool _traceWalking = true;

    private static readonly engine.Dc _dcStamina = engine.Dc.TaleEntity;


    protected override void OnLogicalFrame(object sender, float dt)
    {
        if (_engine.State != Engine.EngineState.Running) return;

        Vector3 vOrgTargetPos;
        Vector3 vOrgTargetVelocity;
        Quaternion qOrgTargetOrientation;

        Vector3 vNewTargetPos = Vector3.Zero;
        Vector3 vNewTargetVelocity = Vector3.Zero;
        Quaternion qNewTargetOrientation = Quaternion.Identity;
        
        /*
         * Read either from the object or take the initial position.
         */
        if (!_eTarget.Has<engine.joyce.components.Transform3>())
        {
            vOrgTargetPos = StartPosition;
            qOrgTargetOrientation = StartOrientation;
        }
        else
        {
            ref var cTransform3 = ref _eTarget.Get<Transform3>();
            vOrgTargetPos = cTransform3.Position;
            qOrgTargetOrientation = cTransform3.Rotation;
        }
        
        CharacterAnimState newAnimState = _characterAnimState;

        var vuFront = -Vector3.UnitZ;
        var vuUp = Vector3.UnitY;
        var vuRight = Vector3.UnitX;

        /*
         * In a perfect world, front and up are derived from the camera.
         * If we have a camera, load the camera orientation.
         */
        Quaternion qCameraOrientation = qOrgTargetOrientation;
        if (_eCamera != default && _eCamera.IsAlive && _eCamera.IsEnabled())
        {
            if (_eCamera.Has<Transform3ToWorld>())
            {
                ref var cTransform = ref _eCamera.Get<Transform3ToWorld>();
                vuRight = new Vector3(cTransform.Matrix.M11, cTransform.Matrix.M12, cTransform.Matrix.M13);
                vuRight.Y = 0f;
                
                /*
                 * Emergency workaround.
                 */
                if (vuRight.LengthSquared() == 0f)
                {
                    vuRight = Vector3.UnitX;
                }

                vuRight = Vector3.Normalize(vuRight);
                vuUp = Vector3.UnitY;
                vuFront = -Vector3.Cross(vuRight, vuUp);
            }
        } else
        if (_eTarget.Has<engine.joyce.components.Transform3ToParent>())
        {
            /*
             * First read target position/orientation
             */
            var cToParent = _eTarget.Get<engine.joyce.components.Transform3ToParent>();

            /*
             * We cheat a bit, reading the matrix for the direction matrix,
             * applying the position change to the transform parameters,
             * applying rotation directly to the transform parameters.
             */
            vuFront = new Vector3(-cToParent.Matrix.M31, -cToParent.Matrix.M32, -cToParent.Matrix.M33);
            vuUp = new Vector3(cToParent.Matrix.M21, cToParent.Matrix.M22, cToParent.Matrix.M23);
            vuRight = new Vector3(cToParent.Matrix.M11, cToParent.Matrix.M12, cToParent.Matrix.M13);
        }

        /*
         * Keep player in bounds.
         */
        if (!MetaGen.AABB.Contains(vOrgTargetPos))
        {
            lock (_engine.Simulation)
            {
                _eTarget.Set(new Transform3(true, CameraMask, StartOrientation, StartPosition));
            }
            _eTarget.Set(new engine.joyce.components.Motion(Vector3.Zero));
            return;
        }

        I.Get<builtin.controllers.InputController>().GetControllerState(out var controllerState);

        /*
         * KAR-603: the lock. Pressing chooses (or moves on, or releases); every frame the target
         * must still stand in a fight within reach. Locked, "front" is the way to the target, so
         * steering, the dodge and the facing below all follow it.
         */
        Vector3? v3LockTarget = _updateLockOn(vOrgTargetPos, vuFront);
        if (v3LockTarget is { } v3Lock)
        {
            var vToLock = (v3Lock - vOrgTargetPos) with { Y = 0f };
            if (vToLock.LengthSquared() > 0.01f)
            {
                vuFront = Vector3.Normalize(vToLock);
                vuUp = Vector3.UnitY;
                vuRight = Vector3.Normalize(Vector3.Cross(vuFront, vuUp));
            }
        }

        #if true
        Vector3 vWalkDirection =
            Vector3.UnitX * Single.Clamp(
                controllerState.TouchLeftStickHoriz + controllerState.AnalogLeftStickHoriz + controllerState.WASDHoriz,
                -255f, 255f) / 255f
                +
                -Vector3.UnitZ * Single.Clamp(
                    controllerState.TouchLeftStickVert - controllerState.AnalogLeftStickVert + controllerState.WASDVert,
                    -255f, 255f) / 255f
            ;
        float lWalkDirection = vWalkDirection.Length();
        bool haveVelocity = false;
        if (Single.Abs(lWalkDirection) > 0.1f)
        {
            haveVelocity = true; 
        }
        else
        {
            haveVelocity = false;
            vWalkDirection = Vector3.Zero;
            lWalkDirection = 0f;
        }
        #else
        /*
         * front back motion is
         * - analog left stick vertically
         * - touch left stick vertically
         * - keyboard s/w.
         */
        var frontMotion = 0
                          - controllerState.AnalogLeftStickVert
                          + controllerState.TouchLeftStickVert
                          + controllerState.WASDVert;
        if ((_engine.FrameNumber & 0x7) == 0)
        {
            Trace(_dc,
                $"AnalogLeftStickVert = {controllerState.AnalogLeftStickVert}, TouchLeftVert = {controllerState.TouchLeftStickVert}");
        }

        /*
         * left / right motion (strafe) is
         * - analog left stick horizontally
         * - touch left stick horiz
         * - keyboard a/d 
         */
        var rightMotion = 0 
                          + controllerState.AnalogLeftStickHoriz
                          + controllerState.TouchLeftStickHoriz
                          + controllerState.WASDHoriz;

        /*
         * Orientation is derived from camera.
         */
        
        bool haveVelocity = false;

        Vector3 vuWalkDirection = Vector3.Zero;
        /*
         * Set the movement velocity according to the inputs.
         */
        if (frontMotion > 0.2f)
        {
            vuWalkDirection += -Vector3.UnitZ;
            haveVelocity = true;
        }
        else if (frontMotion < -0.2f)
        {
            vuWalkDirection += Vector3.UnitZ;
            haveVelocity = true;
        }

        if (rightMotion > 0.2f)
        {
            vuWalkDirection += Vector3.UnitX;
            haveVelocity = true;
        }
        else if (rightMotion < -0.2f)
        {
            vuWalkDirection += -Vector3.UnitX;
            haveVelocity = true;
        }
        #endif

        /*
         * KAR-601 (combat C2): a tap of run dodges - a dash in the direction the player steers, or
         * straight back when not steering. Not while drinking, in the air or knocked out, and not
         * again until it ends; it costs stamina and is refused at 0, like a punch.
         */
        var stamina = nogame.modules.fight.PlayerStaminaModule.Current?.Budget;
        var flasks = nogame.modules.fight.FlaskModule.Current;
        _runTap.Tick(dt);
        _dodge.Tick(dt);
        // KAR-602: a strike that landed stops the player for a moment - no block, punch or dodge.
        if (nogame.modules.fight.PlayerGuard.TakeFlinch()) _guard.Flinch();
        if (_isDodgeTriggered)
        {
            _isDodgeTriggered = false;
            if (flasks is { IsDrinking: true } || _jumpState != JumpState.Grounded
                || nogame.modules.fight.KnockoutModule.IsKnockedOut || _guard.IsFlinching)
            {
                Trace(_dcStamina, $"WalkController: dodge refused - drinking, airborne, knocked out or flinching.");
            }
            else if (!_dodge.TryStart(stamina))
            {
                Trace(_dcStamina, $"WalkController: dodge refused - {(_dodge.IsDodging ? "already dodging" : "out of stamina")}.");
            }
            else
            {
                Vector3 vSteer = -vWalkDirection.Z * vuFront + vWalkDirection.X * vuRight;
                vSteer.Y = 0f;
                _dodgeTurns = haveVelocity && vSteer.LengthSquared() > 1e-6f;
                if (_dodgeTurns)
                {
                    _vuDodge = Vector3.Normalize(vSteer);
                }
                else
                {
                    var vFacing = Vector3.Transform(-Vector3.UnitZ, qOrgTargetOrientation) with { Y = 0f };
                    _vuDodge = vFacing.LengthSquared() > 1e-6f ? -Vector3.Normalize(vFacing) : Vector3.UnitZ;
                }
                if (_attackState == AttackState.Attacking)
                {
                    _attackState = AttackState.Peaceful;
                    _setHandArmed(false);
                }
                I.Get<EventQueue>().Push(new Event(nogame.characters.citizen.ConfrontEvents.PlayerDodge,
                    (++_dodgeNumber).ToString()));
            }
        }
        bool isDashStart = _dodge.IsDodging && _dodge.Elapsed == 0f;
        if (_dodge.IsDodging)
        {
            // No punch, drink or jump until the dodge ends (plan §2.2).
            _isFireTriggered = false;
            _isDrinkTriggered = false;
            _jumpTriggered = false;
        }

        /*
         * KAR-593 (owner D9): the drink action starts a drink - FlaskModule decides whether it may.
         * While drinking the player stands still and throws no punch, until there is a drink clip.
         */
        if (_isDrinkTriggered)
        {
            _isDrinkTriggered = false;
            // KAR-602: no drink from behind the guard.
            if (!_guard.IsBlocking) flasks?.TryDrink(striking: _attackState == AttackState.Attacking);
        }
        if (flasks is { IsDrinking: true })
        {
            haveVelocity = false;
            _isFireTriggered = false;
            _jumpTriggered = false;
        }

        /*
         * KAR-602 (combat C3, plan §2.3): the guard. While blocking the player walks at half speed,
         * keeps facing the way they face (the guard covers ±70° of it), cannot run or punch, and
         * stamina does not regenerate. A flinch stops the player: no walking, punch or block.
         */
        bool isTriggerHeld = _blockTrigger.Update(controllerState.AnalogLeft2);
        _guard.Tick(_isBlockButtonHeld || isTriggerHeld,
            mayBlock: !_dodge.IsDodging && flasks is not { IsDrinking: true }
                      && _jumpState == JumpState.Grounded && !nogame.modules.fight.KnockoutModule.IsKnockedOut,
            dt);
        bool isBlocking = _guard.IsBlocking;
        if (isBlocking)
        {
            _isFireTriggered = false;
            stamina?.PauseRegen();
        }
        if (_guard.IsFlinching)
        {
            haveVelocity = false;
            _isFireTriggered = false;
        }

        Quaternion qWalkFront; 
        
        
        /*
         * Look, if the attack is supposed to be finished, and we should render standard
         * walking again,
         */
        if (_attackState == AttackState.Attacking)
        {
            uint currentFrame = _engine.FrameNumber;
            if ((currentFrame - _lastAttackFrame) > 23)
            {
                _attackState = AttackState.Peaceful;
                _setHandArmed(false);
            }
        }


        /*
         * KAR-592 (owner D10): running spends stamina; out of it, the player walks.
         */
        bool isRunning = !_dodge.IsDodging && !isBlocking && haveVelocity && _runTap.IsRunning
                         && (stamina == null || stamina.TryRun(dt));

        CharacterAnimState walkAnimState;
        if (haveVelocity)
        {
            /*
             * Walking speed in km/h
             */
            float speed;
            if (isRunning)
            {
                speed = 22f;
            }
            else if (isBlocking)
            {
                speed = 4f;   // KAR-602: half the walking speed behind the guard
            }
            else
            {
                speed = 8f;
            }

            vNewTargetVelocity += (-vWalkDirection.Z * vuFront + vWalkDirection.X * vuRight) * (speed / 3.6f);
            Vector3 vuWalkFront = Vector3.Normalize(vNewTargetVelocity);
            qWalkFront = isBlocking
                ? qOrgTargetOrientation
                : engine.geom.Camera.CreateQuaternionFromPlaneFront(vuWalkFront);

            if (isRunning)
            {
                walkAnimState = CharacterAnimState.Running;
            }
            else
            {
                walkAnimState = CharacterAnimState.Walking;
            }
        }
        else
        {
            vNewTargetVelocity += Vector3.Zero;
            qWalkFront = qOrgTargetOrientation;
            walkAnimState = CharacterAnimState.Idle;
        }

        if (_attackState == AttackState.Peaceful)
        {
            newAnimState = walkAnimState;
        }

        // KAR-602: the guard pose (a stopgap: the right punch held at its opening guard, KAR-608).
        if (isBlocking)
        {
            newAnimState = CharacterAnimState.Blocking;
        }

        /*
         * KAR-601: the dash replaces the walk - DashSpeed along the direction it started in, through
         * the same floor and collision rules below. A dash the player steered faces where it goes;
         * a dash straight back keeps facing the way the player did.
         */
        if (_dodge.IsDodging)
        {
            vNewTargetVelocity = _vuDodge * nogame.modules.fight.Dodge.DashSpeed;
            qWalkFront = _dodgeTurns
                ? engine.geom.Camera.CreateQuaternionFromPlaneFront(_vuDodge)
                : qOrgTargetOrientation;
            newAnimState = CharacterAnimState.Dodging;
        }

        vNewTargetPos = vOrgTargetPos + vNewTargetVelocity * 1f / 60f;
        
        if (_jumpTriggered)
        {
            switch (_jumpState)
            {
                case JumpState.Grounded:
                    _jumpState = JumpState.Starting;
                    
                    /*
                     * Jump impulse: 6 m/s with 20 m/s² gravity gives
                     * 0.9m height and 0.6s total air time.
                     */
                    _verticalImpulse += 6f;
                    break;
            }
            _jumpTriggered = false;
        }

        int forceFrameZero = -1;
        bool isOneShot = false;
        if (isDashStart)
        {
            // Stopgap look (plan §2.2): the running jump, from its start, over the dash.
            isOneShot = true;
            forceFrameZero = 0;
        }
        switch (_jumpState)
        {
            case JumpState.Grounded:
                break;
            case JumpState.Starting:
                newAnimState = CharacterAnimState.Jumping;
                isOneShot = true;
                forceFrameZero = 0;
                break;
            default:
                break;
        }


        /*
         * KAR-592 (owner D10): a punch costs stamina; at 0 it is refused - no swing, no event.
         */
        if (_isFireTriggered && stamina != null && !stamina.TryPunch())
        {
            _isFireTriggered = false;
            Trace(_dcStamina, $"WalkController: punch refused, out of stamina.");
        }

        if (_isFireTriggered)
        {
            uint currentFrame = _engine.FrameNumber;
            bool isShort = (currentFrame - _lastAttackFrame) < 40;
            AttackHand attackHand;
            _isFireTriggered = false;
            #if true
            attackHand = AttackHand.RightHand;
            #else
            if (!isShort)
            {
                attackHand = AttackHand.RightHand;
            }
            else
            {
                if (_lastAttackHand == AttackHand.RightHand)
                {
                    attackHand = AttackHand.LeftHand;
                }
                else
                {
                    attackHand = AttackHand.RightHand;
                }
            }
            #endif

            newAnimState = attackHand == AttackHand.RightHand?CharacterAnimState.PunchingRight:CharacterAnimState.PunchingLeft;
            isOneShot = true;
            forceFrameZero = 15;
            _lastAttackFrame = currentFrame;
            _attackState = AttackState.Attacking;
            _setHandArmed(true);
            /*
             * TALE S4b (KAR-546): the punch as an event - a confrontation judges it by a logical
             * hit test (a resting NPC body can miss the hand's contact, KAR-538). The number
             * tells one punch from the next.
             */
            I.Get<EventQueue>().Push(new Event(PunchEvent, (++_punchNumber).ToString()));
        }

        if (forceFrameZero>=0 || newAnimState != _characterAnimState)
        {
            if (CharacterModelDescription != null && CharacterModelDescription.Model != null &&
                CharacterModelDescription.EntityAnimations.IsAlive)
            {
                var jModel = CharacterModelDescription.Model;

                string strAnimation;
                switch (newAnimState)
                {
                    default:
                    case CharacterAnimState.Idle:
                        strAnimation = CharacterModelDescription.IdleAnimName;
                        break;
                    case CharacterAnimState.Walking:
                        strAnimation = CharacterModelDescription.WalkAnimName;
                        break;
                    case CharacterAnimState.Running:
                        strAnimation = CharacterModelDescription.RunAnimName;
                        break;
                    case CharacterAnimState.Jumping:
                        strAnimation = CharacterModelDescription.JumpAnimName;
                        break;
                    case CharacterAnimState.Dodging:
                        strAnimation = CharacterModelDescription.DodgeAnimName
                                       ?? CharacterModelDescription.JumpAnimName;
                        break;
                    case CharacterAnimState.Blocking:
                        // KAR-608: the right punch's opening guard (BlockGuard.GuardFrame).
                        strAnimation = CharacterModelDescription.PunchRightAnim;
                        forceFrameZero = nogame.modules.fight.BlockGuard.GuardFrame;
                        break;
                    case CharacterAnimState.PunchingLeft:
                        strAnimation = CharacterModelDescription.PunchLeftAnim;
                        break;
                    case CharacterAnimState.PunchingRight:
                        strAnimation = CharacterModelDescription.PunchRightAnim;
                        break;
                }

                var mapAnimations = jModel.AnimationCollection.MapAnimations;
                if (mapAnimations != null && mapAnimations.Count > 0)
                {
                    if (mapAnimations.TryGetValue(
                            strAnimation, out var animation))
                    {
                        // TXWTODO: This is not entirely true with respect to the frame.
                        if (!CharacterModelDescription.EntityAnimations.Has<GPUAnimationState>())
                        {
                            CharacterModelDescription.EntityAnimations.Set(new GPUAnimationState()
                            {
                                AnimationState = CharacterModelDescription.AnimationState
                            });
                        }
                        ref GPUAnimationState cGpuAnimationState = ref CharacterModelDescription.EntityAnimations.Get<GPUAnimationState>();

                        AnimationState animState = CharacterModelDescription.AnimationState;

                        // Determine the frame to use
                        ushort frameToUse = 0;
                        if ((forceFrameZero & 0x8000) == 0)
                        {
                            frameToUse = (ushort) forceFrameZero;
                        }

                        // Use SetAnimation to ensure frame is validated against the new animation.
                        // This prevents race conditions where frame counters from previous animations
                        // could be out of bounds for the new animation.
                        animState.SetAnimation(jModel, strAnimation, frameToUse, isOneShot);
                        if (newAnimState == CharacterAnimState.Blocking)
                        {
                            animState.Hold(nogame.modules.fight.BlockGuard.GuardFrame);
                        }
                    }
                    else
                    {
                        Trace($"Test animation {strAnimation} not found.");
                    }

                    _characterAnimState = newAnimState;
                }
            }
        }
        
        bool isOnGround = false;
        bool needAdjust = true;
        
        /*
         * First clip the height to the floor: the built surface under the walker where there
         * is one - pavement, road, deck - and the terrain only over open ground. The terrain
         * alone lifted the player above the pavement wherever the ground beside the kerb
         * rises, and sank it into the block floor where it falls; walking NPCs stand on the
         * pavement. The probe takes the simulation lock itself, so it runs outside the lock
         * below.
         */
        float terrainWalkingHeight = I.Get<engine.world.MetaGen>().Loader.GetWalkingHeightAt(vNewTargetPos);
        float? surfaceBelow = engine.physics.HoverSurfaceProbe.SurfaceBelow(
            I.Get<engine.physics.API>(), vNewTargetPos, _eTarget);
        float heightAtTarget = engine.physics.HoverSurfaceProbe.WalkingFloorHeight(terrainWalkingHeight, surfaceBelow);

        {
            if (vNewTargetPos.Y < heightAtTarget)
            {
                /*
                 * Are we below ground?
                 */
                // TXWTODO: Emit ground hit if I was above
                vNewTargetPos.Y = heightAtTarget;
                needAdjust = true;

                /*
                 * A jump that is STARTING has not been moved yet - the impulse is only
                 * added to the position on the not-on-ground path further down - so it is
                 * still standing exactly on the floor when this runs. Calling it grounded
                 * here cancels the jump on its own first frame. Snap it out of the terrain
                 * by all means, but do not decide it landed.
                 */
                if (JumpState.Starting != _jumpState)
                {
                    isOnGround = true;
                    _jumpState = JumpState.Grounded;

                    /*
                     * Grounded must mean zero vertical velocity. This branch used to set
                     * the state without clearing the impulse, so every jump attempt that
                     * died here left its +6 behind and the next `_verticalImpulse += 6f`
                     * stacked on top of it.
                     */
                    _verticalImpulse = 0f;
                }
            }
            else if (surfaceBelow != null && JumpState.Grounded == _jumpState
                     && vNewTargetPos.Y > heightAtTarget)
            {
                /*
                 * Standing above a built floor: step down onto it, no faster than the
                 * step-down branch below (20 m/s). Nothing else lowers a walker that is
                 * standing still - the ray cast below looks along the motion, not down,
                 * and only while moving - so one that stepped out of the ship, which rides
                 * a metre above the road, stood in mid air until it walked.
                 */
                vNewTargetPos.Y = Single.Max(heightAtTarget, vNewTargetPos.Y - 20f * 1f / 60f);
                isOnGround = true;
            }
        }

        /*
         * Use raycast in direction of motion to find how far we may go / fall.
         */
        if (needAdjust) lock (_engine.Simulation)
        {
            /*
             * First raycast old position in direction of new front motion
             */
            var aPhysics = I.Get<engine.physics.API>();
            float v2 = vNewTargetVelocity.LengthSquared(); 
            if (v2 > 0.01f)
            {
                Vector3 vuPhysicsFront;
                float v = Single.Sqrt(v2);

                vuPhysicsFront = vNewTargetVelocity / v;
                
                /*
                 * We look into physics front direction for only one physics frame, there's no need for more.
                 * Plus we use a hardcoded radius of 30cm.
                 * And we will collide with anything.
                 */
                float closestCollision = Single.MaxValue;
                CollidableReference? closestCollidable = null;
                CollisionProperties? collisionProperties = null;
                Vector3 vCollision;
                // TXWTODO: Workaround to raycast in eye line.
                aPhysics.RayCastSync(vNewTargetPos + 1.7f*Vector3.UnitY, vuPhysicsFront * 1f/60f, v,
                    (CollidableReference cRef, CollisionProperties props, float t, Vector3 vThisCollision) =>
                    {
                        bool isRelevant = false;
                        bool isMe = false;

                        if (props != null && props.Entity == _eTarget)
                        {
                            isMe = true;
                        }
                        
                        if (!isMe)
                        {
                            if (props != null)
                            {
                                // Trace($"Walk against {props.Name} {props.Entity}");
                                if (0 != (props.Flags & CollisionProperties.CollisionFlags.IsTangible))
                                {
                                    isRelevant = true;
                                }
                            }
                            else
                            {
                                switch (cRef.Mobility)
                                {
                                    case CollidableMobility.Dynamic:
                                    case CollidableMobility.Kinematic:
                                    case CollidableMobility.Static:
                                        isRelevant = true;
                                        break;
                                }
                            }
                        }


                        if (isRelevant)
                        {
                            if (t < closestCollision)
                            {
                                closestCollision = t;
                                closestCollidable = cRef;
                                collisionProperties = props;
                                vCollision = vThisCollision;
                            }
                        }
                    });

                if (closestCollision < Single.MaxValue)
                {
                    // Trace($"Closest collision in {closestCollision} total {collisionDistance}");
                    if (closestCollision < 0.3f)
                    {
                        /*
                         * We would run into a collision, so refuse to walk too far.
                         */

                        float movement = closestCollision - 0.3f;
                        vNewTargetVelocity = Vector3.Zero;
                        vNewTargetPos += vuPhysicsFront * movement;
                        // vNewTargetVelocity = vuPhysicsFront * movement;
                    }
                }
            }
            
            /*
             * Now look how far we could fall down. Again, use our head as a starting point.
             */
            {
                /*
                 * Look down 10m/s / 60frames/s, that should do for most falling.
                 */
                float closestCollision = Single.MaxValue;
                CollidableReference? closestCollidable = null;
                CollisionProperties? collisionProperties = null;
                Vector3 vCollision;
                // TXWTODO: Workaround to raycast in eye line.
                aPhysics.RayCastSync(vNewTargetPos + 1.7f*Vector3.UnitY, -Vector3.UnitY, 1.7f + 20f * 1f/60f,
                    (CollidableReference cRef, CollisionProperties props, float t, Vector3 vThisCollision) =>
                    {
                        bool isRelevant = false;
                        bool isMe = false;

                        if (props != null && props.Entity == _eTarget)
                        {
                            isMe = true;
                        }
                        
                        if (!isMe)
                        {
                            if (props != null)
                            {
                                if (0 != (props.Flags & CollisionProperties.CollisionFlags.IsTangible))
                                {
                                    isRelevant = true;
                                }
                            }
                            else
                            {
                                switch (cRef.Mobility)
                                {
                                    case CollidableMobility.Dynamic:
                                    case CollidableMobility.Kinematic:
                                    case CollidableMobility.Static:
                                        isRelevant = true;
                                        break;
                                }
                            }
                        }

                        if (isRelevant)
                        {
                            if (t < closestCollision)
                            {
                                closestCollision = t;
                                closestCollidable = cRef;
                                collisionProperties = props;
                                vCollision = vThisCollision;
                            }
                        }
                    });

                if (closestCollision < Single.MaxValue)
                {
                    if (closestCollision <= 1.7f)
                    {
                        /*
                         * We have our feet below ground, adjust, upwards. Still, we are on the ground.
                         * adjust, very fast.
                         */
                        vNewTargetPos.Y += 1.7f - closestCollision;

                        /*
                         * ...unless we are pushing off, and THIS is why jumping did
                         * nothing anywhere the city has a physics floor.
                         *
                         * A character standing still puts the floor exactly 1.7 below the
                         * ray origin, so this branch is where it lives every frame. The
                         * launch impulse is only ever added to the position on the
                         * not-on-ground path below, so declaring a Starting jump grounded
                         * here means it is never moved, and the state machine then walks
                         * Starting -> InJump -> Grounded on the next two frames and zeroes
                         * the impulse. The player got two frames of the jump animation and
                         * no altitude, which is exactly what was reported.
                         *
                         * The 1.7..2.0 branch below already knew this - "if we are about
                         * to trigger a jump, we would not glue ourselves to the ground" -
                         * but a character on the floor never reaches it.
                         */
                        isOnGround = JumpState.Starting != _jumpState;
                    }
                    else
                    {
                        if (closestCollision <= 2f)
                        {
                            if (_jumpState != JumpState.Grounded)
                            {
                                /*
                                 * If we are about to trigger a jump, we would not glue ourselves to the ground.
                                 */
                                isOnGround = false;
                            }
                            else
                            {
                                /*
                                 * Well, this is just stepping down, still we are on the ground, adjust, downwards,
                                 * gradually.
                                 */
                                isOnGround = true;
                                var adjust = Single.Max(-20f * 1f / 60f, 1.7f - closestCollision);
                                vNewTargetPos.Y += adjust;
                            }
                        }
                        else
                        {
                            /*
                             * Nothing below us.
                             */
                            isOnGround = false;
                        }
                    }
                }


                if (isOnGround)
                {
                    switch (_jumpState)
                    {
                        /*
                         * There is deliberately no Starting case here any more. Starting
                         * now means "pushing off", and the checks above never report a
                         * pushing-off character as grounded - so this used to be the ONLY
                         * transition out of Starting, and it fired on a jump that had not
                         * moved. Leaving off the ground is what advances the state, and
                         * that happens below.
                         */
                        case JumpState.InJump:
                            _verticalImpulse = 0f;
                            _jumpState = JumpState.Grounded;
                            break;
                    }
                }
                else
                {
                    /*
                     * We are airborne, so a jump that was pushing off has now actually
                     * left the floor. Advancing here rather than on the grounded path also
                     * keeps the animation honest: JumpState.Starting forces the jump clip
                     * back to frame 0, so a state that persisted would restart the
                     * animation every frame instead of playing it once.
                     */
                    if (JumpState.Starting == _jumpState)
                    {
                        _jumpState = JumpState.InJump;
                    }

                    /*
                     * decrease the vertical velocity.
                     */
                    _verticalImpulse -= 20f * 1f / 60f;
                    
                    /*
                     * no floor below my feet, start/continue to fall.
                     * Note, that this height (at minimum 30cm) should be above of what we
                     * would fall in this frame. check: after one second we would have
                     * 10m/s, so we would be below 10/60m/s == 1/6 m/s == 16cm / sec in the first frame.
                     * Matter of fact it is much less due to the acceleration curve (x^2 curve).
                     * So we safely can have the character fall downward.
                     */
                    vNewTargetPos.Y += _verticalImpulse * 1f / 60f;
                }

                
            }
        }


        // TXWTODO: Integrate acceleration to velocity to position only at this point.

        /*
         * KAR-560: once in 24 paired game-script runs the walker rose 107 m in one frame - from
         * the pavement to y 138 - and a fight broke off because its NPC could not see the player.
         * Nothing here should lift a walker more than a step or a jump in a frame; say what did.
         */
        if (vNewTargetPos.Y - vOrgTargetPos.Y > MaxRisePerFrame)
        {
            Warning($"WalkController: the walker rose {vNewTargetPos.Y - vOrgTargetPos.Y:F1} m in one frame, "
                    + $"{vOrgTargetPos} -> {vNewTargetPos}: floor {heightAtTarget:F2} (terrain {terrainWalkingHeight:F2}, "
                    + $"surface below {(surfaceBelow is { } sb ? sb.ToString("F2") : "none")}), jump {_jumpState}, "
                    + $"vertical impulse {_verticalImpulse:F2}, attack {_attackState}.");
        }

        // KAR-603: locked on, the player always faces the target - walking, standing, blocking, dodging.
        if (v3LockTarget.HasValue)
        {
            qWalkFront = engine.geom.Camera.CreateQuaternionFromPlaneFront(vuFront);
        }
        var qFinalWalkFront = Quaternion.Slerp(qOrgTargetOrientation, qWalkFront, 0.2f);
        I.Get<TransformApi>().SetTransforms(_eTarget, true, CameraMask, qFinalWalkFront, vNewTargetPos);
        _eTarget.Set(new engine.joyce.components.Motion(vNewTargetVelocity));
        nogame.modules.fight.PlayerGuard.Set(_dodge, _guard);
        
        {
            var gameState = M<AutoSave>().GameState;

            /*
             * Same rule as HoverController: never persist a pose that is not finite. The walking
             * player is kinematic rather than dynamic so it is the less likely of the two to blow
             * up, but both write to the SAME saved fields, and one bad write is a boot loop on the
             * next launch (see HoverController for the full chain).
             */
            bool isPoseUsable =
                Single.IsFinite(vNewTargetPos.X) && Single.IsFinite(vNewTargetPos.Y) && Single.IsFinite(vNewTargetPos.Z)
                && Single.IsFinite(qFinalWalkFront.X) && Single.IsFinite(qFinalWalkFront.Y)
                && Single.IsFinite(qFinalWalkFront.Z) && Single.IsFinite(qFinalWalkFront.W);

            if (isPoseUsable)
            {
                gameState.PlayerPosition = new(vNewTargetPos);
                gameState.PlayerOrientation = new(qFinalWalkFront);
                gameState.PlayerEntity = 1;
            }
            else
            {
                Error($"Refusing to persist a non-finite walking pose: position {vNewTargetPos}, "
                      + $"orientation {qFinalWalkFront}. Keeping the previous saved pose.");
            }
        }
    }


    /**
     * KAR-603: the fight participants the player could lock on to: NPCs with fight health left
     * (FightHealth - a fighter that went down has 0 and drops out).
     */
    private List<nogame.modules.fight.LockCandidate> _lockCandidates()
    {
        var list = new List<nogame.modules.fight.LockCandidate>();
        foreach (var e in _engine.GetEcsWorld().GetEntities()
                     .With<engine.tale.components.FightHealth>()
                     .With<engine.tale.components.TaleNpcId>()
                     .With<Transform3ToWorld>().AsEnumerable())
        {
            if (!(e.Get<engine.tale.components.FightHealth>().Value > 0f)) continue;
            list.Add(new(e.Get<engine.tale.components.TaleNpcId>().NpcId, e.Get<Transform3ToWorld>().Matrix.Translation));
        }
        return list;
    }


    /** KAR-603: one frame of the lock: a press, then the check. Returns the target's position while locked. */
    private Vector3? _updateLockOn(Vector3 vPlayer, Vector3 vuViewFront)
    {
        if (!_isLockOnTriggered && !_lockOn.IsLocked && !_isTouchLockOn)
        {
            if (_reportedLockTarget >= 0) _releaseLockOn();
            return null;
        }
        var candidates = _lockCandidates();
        if (_isTouchLockOn)
        {
            // KAR-604: a tap on a participant switches to it; with nothing locked, the first attacker is.
            if (nogame.modules.fight.PlayerLockOn.TakeTap(out var v2Tap))
            {
                int tapped = _pickTapped(candidates, v2Tap);
                if (tapped >= 0 && _lockOn.Select(tapped, candidates, vPlayer))
                    Trace(_dcStamina, $"WalkController: tapped NPC {tapped} - locked on.");
            }
            _lockOn.Auto(candidates, vPlayer);
        }
        if (_isLockOnTriggered)
        {
            _isLockOnTriggered = false;
            int target = _lockOn.Press(candidates, vPlayer, vuViewFront);
            Trace(_dcStamina, $"WalkController: lock-on pressed - {(target >= 0 ? $"NPC {target}" : "released")} of {candidates.Count} candidate(s).");
        }
        var v3Target = _lockOn.Check(candidates, vPlayer);
        nogame.modules.fight.PlayerLockOn.Set(_lockOn.TargetId, v3Target);
        builtin.controllers.CameraLockOn.Target = v3Target;
        int now = v3Target.HasValue ? _lockOn.TargetId : -1;
        if (now != _reportedLockTarget)
        {
            Trace(_dcStamina, $"WalkController: lock-on now {(now >= 0 ? $"NPC {now}" : "off")} (was {_reportedLockTarget}), frame {_engine.FrameNumber}.");
            _reportedLockTarget = now;
            I.Get<EventQueue>().Push(new Event(LockOnEvent, now >= 0 ? now.ToString() : "off"));
        }
        return v3Target;
    }


    /**
     * KAR-604: the participant a tap at <paramref name="v2Tap"/> (0..1 across and down the screen)
     * picks, through the main camera; -1 if none. Each is aimed at its chest, TapAimHeight up.
     */
    private int _pickTapped(List<nogame.modules.fight.LockCandidate> candidates, System.Numerics.Vector2 v2Tap)
    {
        if (candidates.Count == 0 || !_engine.Camera.TryGet(out var eCamera)
            || !eCamera.Has<Camera3>() || !eCamera.Has<Transform3ToWorld>()) return -1;
        var cCamera = eCamera.Get<Camera3>();
        cCamera.GetViewSize(out var v2ViewSize);
        if (!(v2ViewSize.X > 0f && v2ViewSize.Y > 0f)) return -1;
        cCamera.GetProjectionMatrix(out var mProjection, v2ViewSize);
        cCamera.GetViewMatrix(out var mView, eCamera.Get<Transform3ToWorld>().Matrix);
        var points = new List<(int, System.Numerics.Vector2)>();
        foreach (var c in candidates)
        {
            var at = nogame.modules.fight.LockOn.ToScreen(c.Position + Vector3.UnitY * TapAimHeight,
                mView, mProjection, cCamera.UL, cCamera.LR);
            if (at.HasValue) points.Add((c.NpcId, at.Value));
        }
        return nogame.modules.fight.LockOn.PickOnScreen(points, v2Tap, v2ViewSize.X / v2ViewSize.Y);
    }

    /** KAR-604: a tap aims at a participant this far above its position (metres) - its chest. */
    private const float TapAimHeight = 1.2f;


    private void _releaseLockOn()
    {
        _lockOn.Release();
        _isLockOnTriggered = false;
        nogame.modules.fight.PlayerLockOn.Clear();
        builtin.controllers.CameraLockOn.Target = null;
        if (_reportedLockTarget >= 0)
        {
            _reportedLockTarget = -1;
            I.TryGet<EventQueue>()?.Push(new Event(LockOnEvent, "off"));
        }
    }


    public void InputPartOnInputEvent(Event ev)
    {
        switch (ev.Type)
        {
            case Event.INPUT_BUTTON_PRESSED:
                switch (ev.Code)
                {
                    case "<jump>":
                        _jumpTriggered = true;
                        ev.IsHandled = true;
                        break;
                    case "<run>":
                        _runTap.Press();
                        ev.IsHandled = true;
                        break;
                    case "<attack>":
                        _isFireTriggered = true;
                        ev.IsHandled = true;
                        break;
                    case "<drink>":
                        _isDrinkTriggered = true;
                        ev.IsHandled = true;
                        break;
                    case "<block>":
                        _isBlockButtonHeld = true;
                        ev.IsHandled = true;
                        break;
                    case "<lockon>":
                        _isLockOnTriggered = true;
                        ev.IsHandled = true;
                        break;
                }

                break;
            /*
             * KAR-586: an on-screen button drives the action itself, never a fake control
             * (the CLAUDE.md input rule) - see WalkTouchButton.
             */
            case Event.INPUT_ACTION_PRESSED:
                if (ev.Code == AttackAction)
                {
                    _isFireTriggered = true;
                    ev.IsHandled = true;
                }
                else if (ev.Code == DrinkAction)
                {
                    _isDrinkTriggered = true;
                    ev.IsHandled = true;
                }
                else if (ev.Code == BlockAction)
                {
                    _isBlockButtonHeld = true;
                    ev.IsHandled = true;
                }
                else if (ev.Code == LockOnAction)
                {
                    _isLockOnTriggered = true;
                    ev.IsHandled = true;
                }
                else if (ev.Code == DodgeAction)
                {
                    // KAR-604: the dodge button - nothing to hold, the press dodges.
                    _isDodgeTriggered = true;
                    ev.IsHandled = true;
                }
                break;
            case Event.INPUT_ACTION_RELEASED:
                if (ev.Code == AttackAction)
                {
                    _isFireTriggered = false;
                    ev.IsHandled = true;
                }
                else if (ev.Code == BlockAction)
                {
                    _isBlockButtonHeld = false;
                    ev.IsHandled = true;
                }
                else if (ev.Code == DodgeAction)
                {
                    ev.IsHandled = true;
                }
                break;
            case Event.INPUT_BUTTON_RELEASED:
                switch (ev.Code)
                {
                    case "<run>":
                        // KAR-601: released before it ran, it was a tap - a dodge.
                        if (_runTap.Release()) _isDodgeTriggered = true;
                        ev.IsHandled = true;
                        break;
                    case "<attack>":
                        _isFireTriggered = false;
                        ev.IsHandled = true;
                        break;
                    case "<drink>":
                        ev.IsHandled = true;
                        break;
                    case "<block>":
                        _isBlockButtonHeld = false;
                        ev.IsHandled = true;
                        break;
                    case "<lockon>":
                        ev.IsHandled = true;
                        break;
                }
                break;
       }
    }

    
    protected override void OnModuleDeactivate()
    {
        I.Get<InputEventPipeline>().RemoveInputPart(this);
        _runTap.Reset();
        _dodge.Reset();
        _isDodgeTriggered = false;
        _guard.Reset();
        _blockTrigger.Reset();
        _isBlockButtonHeld = false;
        nogame.modules.fight.PlayerGuard.Clear();
        _releaseLockOn();
        _isTouchLockOn = false;

        _engine.Camera.RemoveOnChange(_onCameraEntityChanged);
    }


    protected override void OnModuleActivate()
    {
        Debug.Assert(_eTarget != default);
        Debug.Assert(_massTarget != 0f);

        _characterAnimState = CharacterAnimState.Unset;
        _attackState = AttackState.Peaceful;
        _setHandArmed(false);
        _runTap.Reset();
        _dodge.Reset();
        _isDodgeTriggered = false;
        _guard.Reset();
        _blockTrigger.Reset();
        _isBlockButtonHeld = false;
        nogame.modules.fight.PlayerGuard.Clear();
        _releaseLockOn();
        nogame.modules.fight.PlayerLockOn.TakeTap(out _);   // a tap from before this walk picks nothing
        _isTouchLockOn = nogame.modules.fight.CombatTouch.IsTouch();

        _eCamera = _engine.Camera.Value;
        _engine.Camera.AddNowOnChange(_onCameraEntityChanged);
        I.Get<InputEventPipeline>().AddInputPart(MY_Z_ORDER, this);
    }
}