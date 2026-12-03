using System;
using System.Numerics;

namespace nogame.quests.Request;


/**
 * How a lift passenger keeps up with the player on foot (KAR-526, lift passenger L-b) - the
 * arithmetic, without the ECS, so it can be tested on its own.
 *
 * The passenger aims at a point behind and beside the player, walks or runs there in a straight
 * line, and stops close to it. There is no path finding: a passenger that falls far behind for
 * a while (a wall, a corner, a sprinting player) steps back in behind the player (owner decision
 * D3, docs/tale/plans/proposed/TALE-LIFT-PASSENGER.md).
 */
public static class PassengerFollow
{
    /** Where the passenger wants to be: this far behind the player... */
    public const float Behind = 1.5f;
    /** ...and this far to its right. */
    public const float Beside = 1.0f;

    /** Walking speed, the player's (WalkController: 8 km/h). */
    public const float WalkSpeed = 8f / 3.6f;
    /** Running speed, a little above the player's 22 km/h so a running player can be caught up with. */
    public const float RunSpeed = 24f / 3.6f;
    /** Farther than this from its target, the passenger runs. */
    public const float RunBeyond = 4f;
    /** Closer than this, it stands. */
    public const float StopWithin = 0.5f;

    /** Farther than this from the player for longer than LostSeconds, it steps back in. */
    public const float LostDistance = 25f;
    public const float LostSeconds = 3f;
    /** Where it steps back in: this far behind the player. */
    public const float StepBackBehind = 2f;


    public enum Gait { Idle, Walk, Run }


    /**
     * The point behind and beside the player, on the player's height. <paramref name="forward"/>
     * is the player's facing; only its horizontal part counts.
     */
    public static Vector3 TargetFor(in Vector3 player, in Vector3 forward, float behind = Behind, float beside = Beside)
    {
        var flat = new Vector3(forward.X, 0f, forward.Z);
        if (flat.LengthSquared() < 1e-6f) flat = -Vector3.UnitZ;
        flat = Vector3.Normalize(flat);
        var right = new Vector3(-flat.Z, 0f, flat.X);
        return player - flat * behind + right * beside;
    }


    /**
     * One step toward <paramref name="target"/>: the new position (on the target's height) and
     * the gait it moved in. Never overshoots.
     */
    public static (Vector3 Position, Gait Gait) Step(in Vector3 position, in Vector3 target, float dt)
    {
        var delta = new Vector3(target.X - position.X, 0f, target.Z - position.Z);
        float distance = delta.Length();
        if (distance <= StopWithin) return (position with { Y = target.Y }, Gait.Idle);

        var gait = distance > RunBeyond ? Gait.Run : Gait.Walk;
        float speed = gait == Gait.Run ? RunSpeed : WalkSpeed;
        float move = MathF.Min(speed * dt, distance - StopWithin * 0.5f);
        var next = position + delta / distance * move;
        return (next with { Y = target.Y }, gait);
    }


    /**
     * Counts how long the passenger has been lost. Update every frame with its distance to the
     * player; true on the frame it should step back in (the clock then restarts).
     */
    public struct LostClock
    {
        private float _lostFor;

        public bool Update(float distanceToPlayer, float dt)
        {
            if (distanceToPlayer <= LostDistance)
            {
                _lostFor = 0f;
                return false;
            }
            _lostFor += dt;
            if (_lostFor < LostSeconds) return false;
            _lostFor = 0f;
            return true;
        }
    }
}
