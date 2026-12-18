using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Globalization;
using System.Numerics;
using System.Security.AccessControl;
using BepuPhysics;
using BepuPhysics.Collidables;
using engine;
using engine.joyce.components;
using engine.news;
using engine.physics;
using static engine.Logger;

namespace builtin.controllers;

public class FollowCameraController : AController, IInputPart
{
    private static readonly engine.Dc _dc = engine.Dc.Engine;

    private object _lo = new();

    DefaultEcs.Entity _eTarget;
    public DefaultEcs.Entity Target
    {
        get => _eTarget;
        set => _eTarget = value;
    }
    
    DefaultEcs.Entity _eCarrot;
    public DefaultEcs.Entity Carrot
    {
        get => _eCarrot;
        set => _eCarrot = value;
    }   

    /**
     * Aggregated rotation around Y axis.
     */
    private Quaternion _qStickYAxisOffset = Quaternion.Identity;
    
    /**
     * Low pass filtered current x position of virtual analog controller stick represented as
     * rotation around Y axis.
     */
    private Quaternion _qPreviousStickYAxisDrive = Quaternion.Identity;
    
    /**
     * Aggregated rotation around X axis.
     */
    private Quaternion _qStickXAxisOffset = Quaternion.Identity;

    /**
     * Low pass filtered current y position of virtual analog controller stick represented as
     * rotation around X axis.
     */
    private Quaternion _qPreviousStickXAxisDrive = Quaternion.Identity;
    
    private Vector3 _vPreviousCameraPosition;
    private Vector3 _vPreviousCameraOffset;
    private Quaternion _qLastPerfectCameraRotation = Quaternion.Identity;
    private Vector2 _v2MouseOffseting;
    private Vector2 _v2StickOffset;
    private Vector2 _v2MouseMove;
    private Vector2 _v2RightTouchMove;
    float _lastMouseMove = 0f;
    private float _lastLeftStickYAxisMove = 0f;
    private bool _firstFrame = true;
    private bool _isInputEnabled = true;
    private bool _mouseOffsetsCamera = false;

    private float _previousZoomDistance = 33f;

    /**
     * Multiplier on the zoom distance recommended by the game for the current way of
     * moving (see ZoomDistanceFor). 1.0 until the game says otherwise.
     */
    private float _scaleFactor = 1.0f;
    
    public static string EventTypeRequestMode = "builtin.controllers.followCameraController.RequestMode";
    public static string EventTypeRecommendDistance = "builtin.controllers.followCameraController.RecommendDistance";

    public float MY_Z_ORDER { get; set; } = 21f;
    

    public float ORIENTATION_SLERP_AMOUNT { get; set; } = 0.07f;
    public float CAMERA_BACK_TO_ORIENTATION_SLERP_AMOUNT { get; set; } = 0.01f;
    public float ZOOM_SLERP_AMOUNT { get; set; } = 0.2f;
    public float ZOOM_MIN_DISTANCE { get; set; } = 5f;
    public float ZOOM_MAX_DISTANCE { get; set; } = 133f;
    public float ZOOM_STEP_FRACTION { get; set; } = 60f;
    public float MOUSE_RELATIVE_AMOUNT { get; set; } = 0.03f;
    public float RIGHT_TOUCH_RELATIVE_AMOUNT { get; set; } = 180f;
    public float MOUSE_RETURN_SLERP { get; set; } = 0.98f;
    public float STICK_Y_RETURN_SLERP { get; set; } = 0.98f;
    public float MOUSE_INACTIVE_BEFORE_RETURN_TIMEOUT { get; set; } = 1.6f;
    public float STICK_INACTIVE_BEFORE_RETURN_TIMEOUT { get; set; } = 1.6f;
    public float FOLLOW_AFTER_MOVING_FOR { get; set; } = 0.4f;
    public float ADJUST_AFTER_STOPPING_FOR { get; set; } = 0.5f;
    public float CONSIDER_ORIENTATION_WHILE_DRIVING { get; set; } = 0.9f;

    public float STICK_VERTICAL_SENSITIVITY { get; set; } = 80f;
    public float STICK_HORIZONTAL_SENSITIVITY { get; set; } = 180f;

    public float YAngleDefault { get; set; } = 2f;

    /** KAR-603: locked on, the camera looks at this share of the way from the player to the target. */
    public float LOCK_ON_LOOK_SHARE { get; set; } = 0.35f;
    
    public float CameraRadius { get; set; } = 0.5f;
    public float CameraMass { get; set; } = 0.5f;

    public float CameraDistance { get; set; } = 0.25f;
    public float CameraMinDistance { get; set; } = 2.0f;

    public string CameraPhysicsName { get; set; } = "CameraPhysics";

    private BodyReference _prefCameraBall;
    private BodyReference _prefPlayer;

    private float _dtMoving = 0f;
    private float _dtStopped = 0f;

    /**
     * The angles that additionally are applied because of mouse movement
     */
    private Vector2 _vMouseAnglesOffseting;
    
    private static Vector3 _vuUp = new(0f, 1f, 0f);
    private Quaternion _qPreviousCameraFront = Quaternion.Identity;

    private enum CameraAngle
    {
        MiddleBetweenOrientationAndMoving,
        Orientation,
        PreviousFront,
        SlerpBackToOrientation
    };

    private CameraAngle _cameraAngle;
    private CameraAngle _previousCameraAngle;


    private void _buildPhysics()
    {
        lock (_engine.Simulation)
        {
            Vector3 posShip = _prefPlayer.Pose.Position;
            Quaternion rotShip = _prefPlayer.Pose.Orientation;

            var shape = new TypedIndex()
            {
                Packed = (uint)engine.physics.actions.CreateSphereShape.Execute(
                    _engine.PLog, _engine.Simulation, CameraMass, out var pbody
                )
            };  
            var inertia = pbody.ComputeInertia(CameraMass);
            var po = new engine.physics.Object(_engine, _eTarget, inertia, shape,
                posShip, rotShip).AddContactListener();
            _prefCameraBall = _engine.Simulation.Bodies.GetBodyReference(new BodyHandle(po.IntHandle));
            _eTarget.Set(new engine.physics.components.Body(po, _prefCameraBall));
        }
    }


    private void _destroyPhysics()
    {
        _eTarget.Remove<engine.physics.components.Body>();
    }


    /**
     * We maintain an internal zoom state ranging from zero to one.
     */
    private float _zoomState = 0.15f;

    private Vector3 _vCarrotVelocity;
    private bool _traceControllers;

    /**
     * The distance the camera wants to be from the carrot for a given zoom state.
     *
     * zoomState is the 0..1 wheel position, mapped quadratically onto
     * [minDistance, maxDistance] so the first turns of the wheel move the camera by
     * little and the last by a lot. scale is what the game recommends for the way the
     * player is currently moving (MainPlayModule sends FootDistanceScale, 0.46, on foot -
     * KAR-582 - and 1.0 in the hover through EventTypeRecommendDistance) and it multiplies the WHOLE distance,
     * minimum included: on foot the closest the wheel can go has to be closer than the
     * closest the hover can go, and a scale that only shrank the range above the
     * minimum would have both modes meet at the same 5 m with the wheel turned in.
     */
    public static float ZoomDistanceFor(float zoomState, float scale, float minDistance, float maxDistance)
    {
        float zoomFactor = zoomState * zoomState;
        return scale * (minDistance + zoomFactor * (maxDistance - minDistance));
    }


    private float _zoomDistance()
    {
        if (_isInputEnabled)
        {
            float zoomDistance = ZoomDistanceFor(_zoomState, _scaleFactor, ZOOM_MIN_DISTANCE, ZOOM_MAX_DISTANCE);
            zoomDistance = (1f - ZOOM_SLERP_AMOUNT) * _previousZoomDistance + zoomDistance * ZOOM_SLERP_AMOUNT;
            return zoomDistance;
        }
        else
        {
            return _previousZoomDistance;
        }
    }


    /**
     * Read the carrot's velocity.
     *
     * Entities with physics may have exact velocity attached. However, for optimization, physics
     * only are maintained for objects close to the player. For camera targets without valid physics,
     * we might want to consult different sources of information.
     */
    private void _readEntityVelocity(out Vector3 vVelocity)
    {
        bool haveVelocity = false;
        vVelocity = Vector3.Zero;
        lock (_engine.Simulation)
        {
            if (_prefPlayer.Exists)
            {
                if (_prefPlayer.Pose.Position != Vector3.Zero
                    && _prefPlayer.Pose.Orientation != Quaternion.Identity)
                {
                    vVelocity = _prefPlayer.Velocity.Linear;
                    _vCarrotVelocity = vVelocity;
                    haveVelocity = true;
                }
            }
        }

        if (!haveVelocity)
        {
            if (_eCarrot.IsAlive && _eCarrot.Has<engine.joyce.components.Motion>())
            {
                vVelocity = _eCarrot.Get<engine.joyce.components.Motion>().Velocity;
                _vCarrotVelocity = vVelocity;
                haveVelocity = true;
            }
        }
    }


    /**
     * Compute the desired front orientation of the camera.
     */
    private void _computePerfectCameraOrientationMouseOffsets(
        float dt,
        in Matrix4x4 cToParentMatrix,
        out Quaternion qPerfectCameraOrientation)
    {
        /*
         * Count the time we are moving.
         */
        _dtMoving += dt;
        _dtStopped += dt;


        /*
         * Prepare by computing the front orientation of the carrot matrix.
         */
        float l;
        Vector3 vOrientationFront = new Vector3(-cToParentMatrix.M31, 0f, -cToParentMatrix.M33);
        {
            l = vOrientationFront.Length();
            if (l < 0.3f)
            {
                vOrientationFront = new(0f, 0f, -1f);
            }
            else
            {
                vOrientationFront /= l;
            }
        }

        /*
         * First compute the desired direction of the camera. The camera is position up
         * and backward with respect to the direction to the subject (the carrot).
         *
         * If we have physics, we take the velocity of the carrot as direction.
         *
         * If the velocity is too small, we do not change the direction.
         *
         * If we do not have physics, we compute it from the orientation of the target.
         *
         * If the direction has not been initialised before, we derive the direction from
         * the orientation of the target.
         *
         * The "right" vector is computed by assuming the up vector is the y axis.
         * The correct up vector is computed from the front and from the right vector.
         */

        bool isBackward = false;

        //Vector3 vuMovingToFront = default;
        Quaternion qMovingToFront = default;
        //Vector3 vuPreviousFront = default;
        Quaternion qPreviousFront = default;
        //Vector3 vuOrientationFront = default;
        Quaternion qOrientationFront = default;


        /*
         * If we are a physics object that does have linear velocity, we use the
         * linear velocity as a strong motivation to align our view.
         */
        {
            _readEntityVelocity(out var vVelocity);
            Vector2 vVelocity2 = new(vVelocity.X, vVelocity.Z);
            float velocity = vVelocity2.Length();
            if (velocity > 5f / 3.6f)
            {
                var vFront2 = vVelocity2 / velocity;
                Vector3 vuMovingToFront = new Vector3(vFront2.X, 0f, vFront2.Y);

                /*
                 * Also check, if we are riding forward or backward
                 */
                float dir = Vector3.Dot(vuMovingToFront, vOrientationFront);
                if (dir < 0) isBackward = true;

                if (isBackward)
                {
                    vuMovingToFront = -vuMovingToFront;
                }

                qMovingToFront = engine.geom.Camera.CreateQuaternionFromPlaneFront(vuMovingToFront);
                _dtStopped = 0f;
            }
            else
            {
                _dtMoving = 0f;
            }
        }

        qPreviousFront = _qPreviousCameraFront;

        /*
         * Fallback: Use the front according to the transformation matrix.
         */
        {
            var vuOrientationFront = new Vector3(-cToParentMatrix.M31, 0f, -cToParentMatrix.M33);
            l = vuOrientationFront.Length();
            if (l < 0.3f)
            {
                vuOrientationFront = new(0f, 0f, -1f);
            }
            else
            {
                vuOrientationFront /= vuOrientationFront.Length();
            }

            qOrientationFront = engine.geom.Camera.CreateQuaternionFromPlaneFront(vuOrientationFront);
        }


        /*
         * Now let's use the information we have to compute the desired target camera position.
         *
         * Basically:
         * - if we are moving we want to quickly turn to the object and follow it.
         *   However, we want to wait for a short time for the movement to settle.
         * - if we are standing still we want to keep the perspective. If we are standing for longer than
         *   two seconds, we slowly adapt the perspective to the orientation of the carrot.
         *
         * Note, that physics will pull the camera pretty fast and linear to the desired position, so
         * any smooth camera movements should be implemented here.
         */
        Quaternion qFront;
        if (_dtMoving > FOLLOW_AFTER_MOVING_FOR)
        {
            if (qMovingToFront != default)
            {
                _cameraAngle = CameraAngle.MiddleBetweenOrientationAndMoving;
                qFront = Quaternion.Slerp(qMovingToFront, qOrientationFront, CONSIDER_ORIENTATION_WHILE_DRIVING);
            }
            else
            {
                _cameraAngle = CameraAngle.Orientation;
                qFront = qOrientationFront;
            }
        }
        else
        {
            if (qPreviousFront != default)
            {
                if (_dtStopped < ADJUST_AFTER_STOPPING_FOR)
                {
                    _cameraAngle = CameraAngle.PreviousFront;
                    qFront = qPreviousFront;
                }
                else
                {
                    _cameraAngle = CameraAngle.SlerpBackToOrientation;
                    qFront = Quaternion.Slerp(qPreviousFront, qOrientationFront,
                        CAMERA_BACK_TO_ORIENTATION_SLERP_AMOUNT);
                }
            }
            else
            {
                _cameraAngle = CameraAngle.Orientation;
                qFront = qOrientationFront;
            }
        }
        
        /*
         * Rotate the front vector by the mouse orientation.
         */
        #if false
        //var rotRight = Quaternion.CreateFromAxisAngle(Vector3.UnitY, _vMouseAnglesOffseting.Y);
        //rotRight = Quaternion.Concatenate(rotRight, -_qStickYAxisOffset);
        var rotRight = Quaternion.CreateFromAxisAngle(Vector3.UnitY, _vMouseAnglesOffseting.Y);
        rotRight = Quaternion.Concatenate(rotRight, -_qStickYAxisOffset);
        
        qFront = Quaternion.Concatenate(qFront, rotRight);
        #endif
        
        qPerfectCameraOrientation = qFront;
    }


    /**
     * Mouse controls camera while e.g. walking.
     * This is controlled by
     * - mouse horizontal movement
     * - right stick horizontal
     * - right touch horizontal
     */
    private void _computePerfectCameraOrientationMouseControls(
        float dt,
        in Matrix4x4 cToParentMatrix,
        out Quaternion qPerfectCameraOrientation)
    {
        _cameraAngle = CameraAngle.Orientation;
        Quaternion qNewFront = _qPreviousCameraFront;

        float totalAngleOrientation = 0f;
        
        /*
         * The controlling angle camera as used for walking is controlled
         * by
         * - a mouseMoveX offset
         * - a soft camera movement that
         *   - can be excited by analog stick or touch stick
         *   - slowly goes back to the direction of walking.
         */
        if (_v2MouseMove.X != 0)
        {
            float mouseAngleOrientation = -(_v2MouseMove.X) * (float)Math.PI / 180f;
            totalAngleOrientation += mouseAngleOrientation;
        }

        if (_v2RightTouchMove.X != 0)
        {
            float touchAngleOrientation = -(2000f*_v2RightTouchMove.X) * (float)Math.PI / 180f;
            totalAngleOrientation += touchAngleOrientation;
        }

        /*
        * The total resulting rotation around the Y axis consists of
         * - horizontal mouse movement (on desktop)
         * - movement of the right virtual stick on touch
        */
        var rotRight = Quaternion.CreateFromAxisAngle(Vector3.UnitY, totalAngleOrientation);
        
        // TXWTODO: WHy also add the filtered X position when we already added the more immediate touch movement?
        rotRight = Quaternion.Concatenate(rotRight, Quaternion.Slerp(Quaternion.Identity,_qPreviousStickYAxisDrive,10.0f));
        qNewFront = Quaternion.Concatenate(qNewFront, rotRight);

        qPerfectCameraOrientation = qNewFront;
    }
    
    
    /**
     * Compute the desired front orientation of the camera.
     */
    private void _computePerfectCameraOrientation(
        float dt,
        in Matrix4x4 cToParentMatrix,
        out Quaternion qPerfectCameraOrientation)
    {
        if (_mouseOffsetsCamera)
        {
            _computePerfectCameraOrientationMouseOffsets(dt, cToParentMatrix, out qPerfectCameraOrientation);
        }
        else
        {
            _computePerfectCameraOrientationMouseControls(dt, cToParentMatrix, out qPerfectCameraOrientation);
        }
    }
    

    /**
     * Compute the desired camera position.
     *
     * Note, the orientation is included just for historic reasons.
     *
     * The desired position is input to the physics system as a goal to reach.
     * However, buildings, object etc. might obstruct the path so we do not
     * reach it.
     */
    private void _computePlainCameraPos(
        in Vector3 vCarrotPos,
        in Quaternion qFront,
        out Vector3 vPerfectCameraPos,
        out Vector3 vPerfectCameraOffset)
    {

        /*
         * Derive front vector from Quaternion.
         */
        Vector3 vFront = Vector3.Transform(new Vector3(0f, 0f, -1f), qFront);


        #if true
        if (_mouseOffsetsCamera)
        {
            /*
             * Rotate the front vector by the mouse orientation.
             */
            var rotRight = Quaternion.CreateFromAxisAngle(Vector3.UnitY, _vMouseAnglesOffseting.Y);
            rotRight = Quaternion.Concatenate(rotRight, -_qStickYAxisOffset);
            vFront = Vector3.Transform(vFront, rotRight);
            if (_traceControllers && (_engine.FrameNumber & 7) == 0)
            {
                Trace($"_vMouseAnglesOffseting = {_vMouseAnglesOffseting}");
            }

        }
        #endif

        /*
         * Derive right from front and the Y vector, up is straight up,
         * real front then again from -(richt x up)
         */
        engine.geom.Camera.CreateVectorsFromPlaneFront(vFront,
            out var vuPerfectCameraFront, out var vuPerfectCameraRight);

        /*
         * Now we have a camera corrdinate system.
         * Front (i.e. -z) facing the carrot, up and right as we want it.
         *
         * Now let's move the camera back to where we want it to be.
         */
        float zoomDistance = _zoomDistance();
        
        /*
         * Set up the vertical camera angle.
         * Our default is dx = 1 , dy = 0.25, which is about 15 degree (from the horizontal).
         * vMouseAnglesOffseting.X contains the angle to rotate around X, i.e. vertically
         */
        float vertAngle = Single.Clamp(_vMouseAnglesOffseting.X,
            -85f * Single.Pi / 180f, 85f * Single.Pi / 180f);
        
        Quaternion qRot = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -vertAngle);
        qRot = Quaternion.Concatenate(qRot, _qStickXAxisOffset);
        
        var vuDirection = Vector3.Transform(Vector3.UnitZ, qRot);
        
        vPerfectCameraOffset = zoomDistance * vuPerfectCameraFront * vuDirection.Z - zoomDistance  * _vuUp * vuDirection.Y;

        vPerfectCameraPos = vCarrotPos - vPerfectCameraOffset;

    }


    /**
     * The real camera transformation is defined by the positon of the physical camera object
     * and a direction that we want to determine.
     */
    private void _computeRealCameraDirection(
        in Vector3 vRealCameraPosition,
        in Vector3 vCarrotPos,
        out Quaternion qRealCameraOrientation
    )
    {
        var vRealCameraOffset = vCarrotPos - vRealCameraPosition;
        float l = vRealCameraOffset.Length();

        /*
         * `!(l >= 0.5f)`, NOT `l < 0.5f`. They differ on exactly one input, and it is the one
         * that matters: EVERY comparison involving NaN is false, so `l < 0.5f` is false for a
         * NaN length and control falls through to `vRealCameraOffset /= l` below - dividing by
         * NaN, and handing a NaN orientation to the camera.
         *
         * That is what made a transient bad value permanent. Once the camera position is NaN,
         * the next frame's offset is NaN, its length is NaN, this guard declines to fire again,
         * and the camera never renders anything for the rest of the process while OpenAL logs
         * "Listener orientation out of range" every frame. Written in the negated form, the
         * fallback path catches NaN as well as "too close", which is the behaviour the fallback
         * was there to provide in the first place.
         */
        if (!(l >= 0.5f))
        {
            vRealCameraOffset = _vPreviousCameraOffset;
            l = vRealCameraOffset.Length();

            /*
             * Same negation, same reason: _vPreviousCameraOffset can itself be NaN, and this is
             * the last line of defence before a NaN reaches the orientation.
             */
            if (!(l >= 0.5f))
            {
                vRealCameraOffset = new Vector3(0f, 0f, 1f);
            }
            else
            {
                vRealCameraOffset /= l;
            }
        }
        else
        {
            vRealCameraOffset /= l;
        }

        /*
         * Derive
         * - right from front and the Y vector
         * - up from (right x front)
         */
        var vRealCameraRight = Vector3.Cross(vRealCameraOffset, new Vector3(0f, 1f, 0f));
        var vRealCameraUp = Vector3.Cross(vRealCameraRight, vRealCameraOffset);

        /*
         * Compute camera orientation from the coordinate system.
         */
        var qOrientationToCarrot = Quaternion.CreateFromRotationMatrix(
            Matrix4x4.CreateWorld(
                Vector3.Zero,
                vRealCameraOffset,
                vRealCameraUp)
        );

        //var qOrientation = Quaternion.Slerp(_qLastPerfectCameraRotation, qCarrotOrientation, ORIENTATION_SLERP_AMOUNT);
        //_qLastPerfectCameraRotation = qOrientation;
        qRealCameraOrientation = qOrientationToCarrot;
    }


    private void _computeCameraVelocity(float dt, Vector3 vRealCameraPos)
    {
        /*
         * Compute camera object velocity for audio effects etc.
         */
        /*
         * A backstop, NOT the explanation for anything observed - stated plainly because an
         * earlier version of this comment claimed otherwise and was wrong.
         *
         * dt here comes from OnLogicalFrame, and Engine._logicalThreadFunction always passes the
         * fixed invFps (1/60); real elapsed time is consumed by its accumulator, not passed on.
         * So this division is by a constant and CANNOT produce Infinity today, which rules it out
         * as the source of "[ALSOFT] ... Listener velocity out of range". That warning, like the
         * orientation one beside it, comes from a non-finite camera POSITION - OpenAL rejects
         * non-finite listener values, and a NaN position makes both velocity and orientation
         * non-finite at once. One producer, two messages.
         *
         * The guard stays because the constant is an implementation detail of the logical thread,
         * not a contract, and because a non-finite position reaches the listener through here.
         */
        if (!_firstFrame && dt > 0f)
        {
            var vCameraVelocity = (vRealCameraPos - _vPreviousCameraPosition) / dt;
            if (Single.IsFinite(vCameraVelocity.X)
                && Single.IsFinite(vCameraVelocity.Y)
                && Single.IsFinite(vCameraVelocity.Z))
            {
                _eTarget.Set(new engine.joyce.components.Motion(vCameraVelocity));
            }
            else
            {
                Error($"Camera velocity {vCameraVelocity} is not finite "
                      + $"(dt={dt}, pos={vRealCameraPos}, prev={_vPreviousCameraPosition}); "
                      + $"keeping the previous value.");
            }
        }
    }
    

    /**
     * We have a camera position that is too close to our subject.
     * Go and create another angle that is most likely not obstructed (i.e. from the above).
     */
    private void _computeNotTooClose(Vector3 vClose, out Vector3 vNotTooClose)
    {
        vNotTooClose = vClose;
        vClose.Y += _zoomDistance();
    }


    private void _findClosestView(Vector3 vCarrotPosition, in Vector3 vCameraPos, out Vector3 vVisibleCameraPos)
    {
        SortedDictionary<float, CollisionProperties> mapCollisions = new();
        var aPhysics = I.Get<engine.physics.API>();
        Vector3 vDiff = vCameraPos - vCarrotPosition;
        float l = vDiff.Length();
        float maxLength = vDiff.Length();
        lock (_engine.Simulation)
        {
            aPhysics.RayCastSync(vCarrotPosition, vDiff, 1f,
                (CollidableReference cRef, CollisionProperties props, float t, Vector3 vCollision) =>
                {
                    bool isRelevant = false;
                    switch (cRef.Mobility)
                    {
                        case CollidableMobility.Dynamic:
                            break;
                        case CollidableMobility.Kinematic:
                            break;
                        case CollidableMobility.Static:
                            isRelevant = true;
                            break;
                    }

                    if (isRelevant)
                    {
                        mapCollisions[t] = props;
                    }
                });
        }

        Vector3 vClosestCameraPos = vCameraPos;
        if (mapCollisions.Count > 0)
        {
            float l0 = mapCollisions.Keys.First();

            /*
             * This is the real collision.
             * Look, if our way from the carrot to here still would be
             * obstructed by the floor
             */
            if (engine.elevation.Cache.Instance().ElevationCacheRayCast(
                    vCarrotPosition, vDiff, l, out var lFloor))
            {
                /*
                 * Yes, there is a floor intersection.
                 */
                l0 = lFloor;
            }

            /*
             * Use the intersection point offset by 0.5m for the new camera.
             */
            Vector3 vHit = vCarrotPosition + (l0) * vDiff;
            if (l0 < 2f)
            {
                _computeNotTooClose(vHit, out var vNotTooClose);
                vClosestCameraPos = vNotTooClose;
            }
            else
            {
                vClosestCameraPos = vHit;
            }
        }
        else
        {
            /*
             * This is the real collision.
             * Look, if our way from the carrot to here still would be
             * obstructed by the floor
             */
            if (engine.elevation.Cache.Instance().ElevationCacheRayCast(
                    vCarrotPosition, vDiff, l, out var lFloor))
            {
                /*
                 * Yes, there is a floor intersection.
                 */
                vClosestCameraPos = vCarrotPosition + (lFloor) * vDiff;
            }
            else
            {
                vClosestCameraPos = vCameraPos;
            }
            // TXWTODO: from carrot to this position perform a raycast against the floor. 
        }

        vVisibleCameraPos = vClosestCameraPos;
    }


    /**
     * Actually setup the camera to the position and direction requested.
     */
    private void _setRaycastCameraBody(in Vector3 vCarrotPos, in Vector3 vRealCameraPosition,
        in Vector3 vPerfectCameraPos, in Quaternion qUserCameraOrientation)
    {
        Vector3 vFinalCameraPos = vPerfectCameraPos;
        Vector3 vVisibleCameraPos;
        _findClosestView(vCarrotPos, vFinalCameraPos, out vVisibleCameraPos);
        //vVisibleCameraPos = vFinalCameraPos;
        lock (_engine.Simulation)
        {
            _prefCameraBall.Pose.Orientation = qUserCameraOrientation;
            _prefCameraBall.Pose.Position = vVisibleCameraPos;
            _prefCameraBall.Velocity.Linear = Vector3.Zero;
            _prefCameraBall.Velocity.Angular = Vector3.Zero;
        }
        /*
         * Also modify the camera angle with the speed.
         */
        if (_eTarget.Has<Camera3>())
        {
            float relSpeed = (Single.Min(_vCarrotVelocity.Length(), 100f) / 100f);
            _eTarget.Get<Camera3>().Angle = 45f + relSpeed * relSpeed * 45f; 
        }
    }


    /**
     * Apply the idea of the perfect camera position to the real camera.
     */
    private void _applyRealCamera(in Vector3 vCarrotPos, in Vector3 vRealCameraPosition, in Vector3 vPerfectCameraPos,
        in Quaternion qUserCameraOrientation)
    {
        //_servePhysicalCameraBody(vRealCameraPosition, vPerfectCameraPos, qUserCameraOrientation);
        _setRaycastCameraBody(vCarrotPos, vRealCameraPosition, vPerfectCameraPos, qUserCameraOrientation);
    }


    private void _transitionFromRealCameraPos(
        in Vector3 vPerfectCameraPos, in Vector3 vLastRealCameraPos, out Vector3 vDesiredCameraPos)
    {
        // TXWTODO: Slerp or something
        vDesiredCameraPos = 0.9f * vLastRealCameraPos + 0.1f * vPerfectCameraPos;
        // vDesiredCameraPos = vPerfectCameraPos;
    }


    /**
     * Read the current position of the (right) controller stick.
     *
     * Store the current sate in qPreviousStick[XY]AxisDrive and _qStick[XY]AxisOffset .
     */
    private void _computeStickDrive()
    {
        Quaternion qStickYAxisDrive = Quaternion.Identity;
        qStickYAxisDrive = Quaternion.Concatenate(qStickYAxisDrive, Quaternion.CreateFromAxisAngle(Vector3.UnitY, -_v2StickOffset.X / 20f));
        _qPreviousStickYAxisDrive = Quaternion.Slerp(_qPreviousStickYAxisDrive, qStickYAxisDrive, 0.3f);
        
        _qStickYAxisOffset = Quaternion.Concatenate(_qStickYAxisOffset, _qPreviousStickYAxisDrive);
        
        Quaternion qStickXAxisDrive = Quaternion.Identity;
        qStickXAxisDrive = Quaternion.Concatenate(qStickXAxisDrive, Quaternion.CreateFromAxisAngle(Vector3.UnitX, -_v2StickOffset.Y / 20f));

        _qPreviousStickXAxisDrive = Quaternion.Slerp(_qPreviousStickXAxisDrive, qStickXAxisDrive, 0.2f);
        _qStickXAxisOffset = Quaternion.Concatenate(_qStickXAxisOffset, _qPreviousStickXAxisDrive);

    }
    

    protected override void OnLogicalFrame(object sender, float dt)
    {
        if (!_eCarrot.Has<engine.joyce.components.Transform3ToWorld>()
            || !_eCarrot.Has<engine.joyce.components.Transform3>())
        {
            return;
        }
        
        /*
         * We allow the user to move the cam.
         */
        if (_isInputEnabled)
        {
            engine.I.Get<builtin.controllers.InputController>().GetMouseMove(out _v2MouseMove);
            engine.I.Get<builtin.controllers.InputController>().GetRightTouchMove(out _v2RightTouchMove);
            engine.I.Get<builtin.controllers.InputController>().GetStickOffset(out _v2StickOffset);
            // Trace($"_vStickOffset = {_v2StickOffset}, _vMouseMove = {_v2MouseMove}");
            _computeStickDrive();
        }
        else
        {
            _v2MouseMove = Vector2.Zero;
            _v2RightTouchMove = Vector2.Zero;
        }

        _vMouseAnglesOffseting.X = (/*_vStickOffset.Y*STICK_VERTICAL_SENSITIVITY */ + _v2MouseOffseting.Y + YAngleDefault) * (float)Math.PI / 180f;
        _vMouseAnglesOffseting.Y = -(/*_vStickOffset.X*STICK_HORIZONTAL_SENSITIVITY  */ + _v2MouseOffseting.X) * (float)Math.PI / 180f;


        var cToParent = _eCarrot.Get<engine.joyce.components.Transform3ToWorld>();
        
        /*
         * Look slightly above the car.
         */
        var vCarrotPos = cToParent.Matrix.Translation + Vector3.UnitY*1f;

        /*
         * First compute the desired camera position (vPerfectCameraPos).
         * Then transition the real camera to the perfect pos (previous pos + perfect pos => desiredCameraPos)
         * The find a visible, unobstructed place, starting with the desired pos.
         */
        _computePerfectCameraOrientation(dt, cToParent.Matrix, out var qFront);

        /*
         * KAR-603 (combat C4): locked on to a target, the camera's yaw follows the line from the
         * player to the target and it looks at a point between them, so both stay in view.
         */
        if (CameraLockOn.Target is { } v3LockTarget)
        {
            var vToTarget = (v3LockTarget - cToParent.Matrix.Translation) with { Y = 0f };
            float lToTarget = vToTarget.Length();
            if (lToTarget > 0.5f)
            {
                qFront = engine.geom.Camera.CreateQuaternionFromPlaneFront(vToTarget / lToTarget);
                vCarrotPos += vToTarget * LOCK_ON_LOOK_SHARE;
            }
        }

        /*
         * smoothen camera movement.
         */
        qFront = Quaternion.Slerp(_qPreviousCameraFront, qFront, 0.07f);

        /*
         * Derive the perfect camera position from the angle.
         */
        _computePlainCameraPos(
            vCarrotPos,
            qFront,
            out var vPerfectCameraPos,
            out var vPerfectCameraOffset);

        Vector3 vDesiredCameraPos;
        if (false && _vPreviousCameraPosition != default)
        {
            _transitionFromRealCameraPos(vPerfectCameraPos, _vPreviousCameraPosition, out vDesiredCameraPos);
        }
        else
        {
            vDesiredCameraPos = vPerfectCameraPos;
        }

        _findClosestView(vCarrotPos, vDesiredCameraPos, out var vVisibleCameraPos);

        var vRealCameraPosition = vVisibleCameraPos;

        _computeRealCameraDirection(vRealCameraPosition, vCarrotPos, out var qRealCameraOrientation);

        /*
         * Compute real camera object velocity for audio.
         */
        _computeCameraVelocity(dt, vRealCameraPosition);

        /*
         * Some up the relative mouse movement.
         */
        _v2MouseOffseting += _v2MouseMove * MOUSE_RELATIVE_AMOUNT;
        _v2MouseOffseting += _v2RightTouchMove * RIGHT_TOUCH_RELATIVE_AMOUNT;

        /*
         * _v2MouseOffseting is a long-lived accumulator that nothing else ever clears, so a
         * single non-finite input value is not a bad frame - it is the end of rendering for
         * the process. Everything downstream (camera orientation, and through it the OpenAL
         * listener) stays NaN forever: the view spins, goes black, and OpenAL logs "Listener
         * orientation out of range" every frame from then on.
         *
         * Inputs are guarded at their own boundaries (FingerStateHandler rejects non-finite
         * touch positions; Wuka.GameSurface no longer divides by an unlaid-out surface size).
         * This is the backstop that keeps ANY future producer from being unrecoverable, and it
         * is loud because reaching it means one of those boundaries has a hole.
         */
        if (!Single.IsFinite(_v2MouseOffseting.X) || !Single.IsFinite(_v2MouseOffseting.Y))
        {
            Error($"Camera offset became non-finite ({_v2MouseOffseting}) from mouse "
                  + $"{_v2MouseMove} / touch {_v2RightTouchMove}; resetting to zero.");
            _v2MouseOffseting = Vector2.Zero;
        }
        if (Single.Abs(_v2MouseMove.X) < 0.002f 
            && Single.Abs(_v2MouseMove.Y) < 0.002f 
            && Single.Abs(_v2RightTouchMove.X) < 0.002f
            && Single.Abs(_v2RightTouchMove.Y) < 0.002f)
        {
            _lastMouseMove += dt;
        }
        else
        {
            _lastMouseMove = 0f;
        }

        /*
         * Gated on the Dc.Input category, not on _traceControllers - that field is declared and
         * read but NEVER ASSIGNED, so every trace behind it has always been dead code.
         *
         * This is the line that answers "are the touch values unexpectedly high?", because it
         * prints the input next to the CAMERA ANGLE IN DEGREES it produces, which is the number
         * anyone actually has an intuition about. The conversion is
         * _v2MouseOffseting += _v2RightTouchMove * RIGHT_TOUCH_RELATIVE_AMOUNT, and
         * _v2MouseOffseting is then read directly as degrees.
         *
         * With RIGHT_TOUCH_RELATIVE_AMOUNT at 180 and the Android producer normalising to 0..1,
         * a swipe across the full screen height is 180 degrees of pitch - and pitch is clamped to
         * +/-85, so slightly under half a screen already saturates it. Horizontally it is worse:
         * RightStickFingerState scales X by 16/9 first, so a full-width swipe is ~320 degrees.
         * Compare MOUSE_RELATIVE_AMOUNT at 0.03 against a mouse delta in PIXELS - about 30 degrees
         * per 1000 px. The two paths are three orders of magnitude apart in input units, which is
         * exactly the shape of an assumption that survived a change of input backend.
         */
        if ((_engine.FrameNumber & 7) == 0
            && (_v2RightTouchMove != Vector2.Zero || _v2MouseMove != Vector2.Zero))
        {
            Trace(engine.Dc.Input,
                $"touchMove={_v2RightTouchMove} mouseMove={_v2MouseMove} "
                + $"-> offset={_v2MouseOffseting} deg "
                + $"(pitch={_v2MouseOffseting.Y + YAngleDefault:F1} deg before the +/-85 clamp, "
                + $"yaw={-_v2MouseOffseting.X:F1} deg; "
                + $"touch x{RIGHT_TOUCH_RELATIVE_AMOUNT}, mouse x{MOUSE_RELATIVE_AMOUNT})");
        }

        if (Single.Abs(_v2StickOffset.X) < 0.002)
        {
            _lastLeftStickYAxisMove += dt;
        }
        else
        {
            _lastLeftStickYAxisMove = 0f;
        }


        //var vUserCameraFront = 
        //    vRealCameraFront * (float)Math.Cos(-angleY)
        //    + vRealCameraRight * (float)Math.Sin(-angleY);

        _vPreviousCameraOffset = vPerfectCameraOffset;
        _qPreviousCameraFront = qFront;
        _vPreviousCameraPosition = vRealCameraPosition;
        _previousZoomDistance = _zoomDistance();
        _previousCameraAngle = _cameraAngle;

        /*
         * Apply relative mouse movement
         */
        var qUserCameraOrientation = qRealCameraOrientation; 
    
        /*
         * Now we have computed the position we want to target the camera object to.
         */
        _applyRealCamera(vCarrotPos, vRealCameraPosition, vPerfectCameraPos, qUserCameraOrientation);

        /*
         * Look, how to deal with the mouse offset. If the camera quaternion is reasonably identical
         * to the object
         */

        if (_mouseOffsetsCamera)
        {
            /*
             * ramp down mouse offset after 1.5s of inactivity.
             */
            if (_lastMouseMove > MOUSE_INACTIVE_BEFORE_RETURN_TIMEOUT)
            {
                _v2MouseOffseting *= MOUSE_RETURN_SLERP;
            }
        }
        else
        {
        }

        if (_lastLeftStickYAxisMove > STICK_INACTIVE_BEFORE_RETURN_TIMEOUT)
        {
            _qStickYAxisOffset =
                Quaternion.Slerp(_qStickYAxisOffset, Quaternion.Identity, STICK_Y_RETURN_SLERP);
        }

        _firstFrame = false;
    }


    public void ForcePreviousZoomDistance(float dist)
    {
        _previousZoomDistance = dist;
    }


    public void InputPartOnInputEvent(engine.news.Event ev)
    {
        if (ev.Type != Event.INPUT_MOUSE_WHEEL) return;

        ev.IsHandled = true;
        
        /*
         * size y contains the delta.
         */
        float deltaZoomStep = -ev.PhysicalPosition.Y / ZOOM_STEP_FRACTION;
        lock (_lo)
        {
            _zoomState = Single.Clamp(_zoomState + deltaZoomStep, 0f, 1f);
        }
    }


    public void EnableInput(bool isInputEnabled)
    {
        _isInputEnabled = isInputEnabled;
    }


    private void _onRequestMode(Event ev)
    {
        switch (ev.Code)
        {
            default:
            case "MouseOffsetsCamera":
                _mouseOffsetsCamera = true;
                break;
            case "MouseControlsCamera":
                _mouseOffsetsCamera = false;
                break;
        }
        if (_traceControllers) Trace($"Control mode switched to {_mouseOffsetsCamera}");
    }


    /**
     * The recommendation travels as text ("0.46" on foot since KAR-582, "0.25" before). It is
     * parsed with the invariant culture on purpose: Convert.ToDouble reads it in the CURRENT
     * culture, and on a German Windows "0.25" is twenty-five (the point is a thousands
     * separator there), which would put the foot camera 25 times further away instead of
     * closer. The sender formats it with the invariant culture too.
     * That defect was invisible for as long as _scaleFactor was never read.
     */
    public static float ParseRecommendedDistance(string code)
        => float.Parse(code, NumberStyles.Float, CultureInfo.InvariantCulture);


    private void _onRecommendDistance(Event ev)
    {
        _scaleFactor = ParseRecommendedDistance(ev.Code);
    }
    
    
    protected override void OnModuleDeactivate()
    {
        I.Get<InputEventPipeline>().RemoveInputPart(this);
        _destroyPhysics();
    }


    protected override void OnModuleActivate()
    {
        Debug.Assert(_eTarget != default);
        Debug.Assert(_eCarrot != default);
        
        if (_eCarrot.Has<engine.physics.components.Body>())
        {
            _prefPlayer = _eCarrot.Get<engine.physics.components.Body>().Reference;
        }
        else if (_eCarrot.Has<engine.physics.components.Body>())
        {
            _prefPlayer = _eCarrot.Get<engine.physics.components.Body>().Reference;
        }
        else
        {
            ErrorThrow<InvalidOperationException>($"Entity {_eCarrot} does not have physics attached.");
            return;
        }


        if (_eTarget.Has<engine.physics.components.Body>())
        {
            ErrorThrow<InvalidOperationException>($"Entity {_eTarget} already has physics attached.");
        }
    
        _zoomState = CameraDistance;
        _buildPhysics();
        I.Get<InputEventPipeline>().AddInputPart(MY_Z_ORDER, this);
        
        Subscribe(EventTypeRequestMode, _onRequestMode);
        Subscribe(EventTypeRecommendDistance, _onRecommendDistance);
    }
}
