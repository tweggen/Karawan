using System;
using System.Numerics;
using DefaultEcs;
using engine;
using engine.behave;
using nogame.characters.citizen;
using static engine.Logger;

namespace nogame.quests.Request;


/**
 * The lift passenger's behaviour (KAR-526, lift passenger L-b): on foot it follows the player -
 * walking, running, standing - and while the player drives it rides along unseen, appearing
 * beside the player again on getting out.
 *
 * It reads the player's pose and mode from the GameState, which the walk and hover controllers
 * write every frame (PlayerEntity: 0 ship, 1 walker), so it never touches the player entity -
 * which passes through default during every switch.
 *
 * The passenger has no physics body (LiftPassenger): it moves its transform directly, collides
 * with nothing, and so can neither be run over nor push anything. Its animation is driven every
 * frame until it takes (AnimationDriver), not set once.
 */
public class FollowPlayerBehavior : ABehavior
{
    public required string IdleAnimName { get; init; }
    public required string WalkAnimName { get; init; }
    public required string RunAnimName { get; init; }

    private AnimationDriver _driver;
    private PassengerFollow.Gait _gait = PassengerFollow.Gait.Idle;
    private PassengerFollow.LostClock _lost;
    private Vector3 _position;
    private bool _placed;
    private bool _riding;
    private Quaternion _orientation = Quaternion.Identity;

    /** Read by the quest: is the passenger in the ship with the player right now? */
    public bool IsRiding => _riding;

    /** Where it stands; the quest releases the real NPC here. */
    public Vector3 Position => _position;

    /**
     * KAR-527: set when the ride ends at the destination - the passenger walks to this point (its
     * door) instead of following the player; seen nowhere while it rides in the ship, it is
     * simply there.
     */
    public Vector3? WalkTo { get; set; }

    public bool HasArrived => WalkTo is { } w && Vector3.Distance(_position with { Y = 0f }, w with { Y = 0f })
        <= PassengerFollow.StopWithin;


    public override void Behave(in Entity entity, float dt)
    {
        if (!entity.IsAlive) return;
        var gameState = nogame.modules.tale.TaleNarrationBindings.TryGetGameState();
        if (gameState == null) return;

        Vector3 player = gameState.PlayerPosition;
        Quaternion playerOrientation = gameState.PlayerOrientation;
        Vector3 forward = Vector3.Transform(-Vector3.UnitZ, playerOrientation);
        bool driving = gameState.PlayerEntity == 0;
        var transforms = I.Get<engine.joyce.TransformApi>();

        if (WalkTo is { } walkTo)
        {
            if (driving || _riding || !_placed)
            {
                _position = walkTo;
                _placed = true;
                transforms.SetTransforms(entity, !driving && !_riding, 0x0000ffff, _orientation, _position);
                return;
            }
            var (stepTo, walkGait) = PassengerFollow.Step(_position, walkTo, dt);
            _face(stepTo - _position);
            _position = stepTo;
            transforms.SetTransforms(entity, true, 0x0000ffff, _orientation, _position);
            _animate(entity, walkGait);
            return;
        }

        if (driving)
        {
            // Inside the ship: unseen, at the ship.
            _riding = true;
            _position = player;
            _placed = true;
            transforms.SetTransforms(entity, false, 0x0000ffff, _orientation, _position);
            return;
        }

        if (_riding || !_placed)
        {
            // Out of the ship, or just created: beside the walker.
            _riding = false;
            _placed = true;
            _position = PassengerFollow.TargetFor(player, forward, 0f, PassengerFollow.Beside * 1.5f);
            _lost = default;
        }

        if (_lost.Update(Vector3.Distance(_position with { Y = 0f }, player with { Y = 0f }), dt))
        {
            _position = PassengerFollow.TargetFor(player, forward, PassengerFollow.StepBackBehind, 0f);
            Trace($"Lift passenger lost the player; stepping back in behind at {_position}.");
        }

        var target = PassengerFollow.TargetFor(player, forward);
        var (next, gait) = PassengerFollow.Step(_position, target, dt);
        _face(next - _position);
        _position = next;
        transforms.SetTransforms(entity, true, 0x0000ffff, _orientation, _position);
        _animate(entity, gait);
    }


    private void _face(in Vector3 moved)
    {
        var flat = moved with { Y = 0f };
        if (flat.LengthSquared() <= 1e-6f) return;
        _orientation = Quaternion.CreateFromRotationMatrix(
            Matrix4x4.CreateWorld(Vector3.Zero, Vector3.Normalize(flat), Vector3.UnitY));
    }


    private void _animate(in Entity entity, PassengerFollow.Gait gait)
    {
        if (gait != _gait)
        {
            _gait = gait;
            _driver.Reset();
        }
        _driver.Drive(entity, nameof(FollowPlayerBehavior), gait switch
        {
            PassengerFollow.Gait.Run => RunAnimName,
            PassengerFollow.Gait.Walk => WalkAnimName,
            _ => IdleAnimName
        });
    }
}
