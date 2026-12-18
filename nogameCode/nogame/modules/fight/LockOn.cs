using System;
using System.Collections.Generic;
using System.Numerics;

namespace nogame.modules.fight;


/** KAR-603: one NPC the player could lock on to - a fight participant still standing. */
public readonly record struct LockCandidate(int NpcId, Vector3 Position);


/**
 * KAR-603 (combat C4, docs/tale/plans/proposed/TALE-FIGHT-STAGE-C.md §2.4, owner E4): which fight
 * opponent the player is locked on to.
 *
 *   - The first press locks the candidate nearest the centre of view within LockRange (the smallest
 *     flat angle between the view's front and the direction to it; the nearer one on a tie).
 *   - Each further press moves to the best candidate not yet locked in this round; when none is
 *     left the lock releases, and the next press starts a new round. A round visits every
 *     participant once, however the view turns in between.
 *   - The lock releases when its target is no candidate any more (down, its fight over, gone) or
 *     is beyond ReleaseRange.
 *
 * Pure, so xUnit links it; WalkController owns one (logical thread).
 */
public sealed class LockOn
{
    public const float LockRange = 15f;
    public const float ReleaseRange = 20f;

    /** The locked NPC; negative when not locked. */
    public int TargetId { get; private set; } = -1;

    public bool IsLocked => TargetId >= 0;

    private readonly HashSet<int> _visited = new();


    /**
     * The lock control was pressed. <paramref name="viewFront"/> is where the camera looks.
     * Returns the new target, or -1 when this press released the lock.
     */
    public int Press(IReadOnlyList<LockCandidate> candidates, Vector3 player, Vector3 viewFront)
    {
        if (IsLocked) _visited.Add(TargetId);
        else _visited.Clear();
        int next = Choose(candidates, player, viewFront, _visited);
        if (next < 0)
        {
            Release();
            return -1;
        }
        TargetId = next;
        return next;
    }


    /**
     * Once a frame: is the target still lockable? Releases when it is not among
     * <paramref name="candidates"/> or is beyond ReleaseRange. Returns the target's position when
     * the lock holds.
     */
    public Vector3? Check(IReadOnlyList<LockCandidate> candidates, Vector3 player)
    {
        if (!IsLocked) return null;
        foreach (var c in candidates)
        {
            if (c.NpcId != TargetId) continue;
            if (_flatDistance(c.Position, player) > ReleaseRange) break;
            return c.Position;
        }
        Release();
        return null;
    }


    public void Release()
    {
        TargetId = -1;
        _visited.Clear();
    }


    /**
     * The candidate nearest the centre of view within LockRange, skipping <paramref name="skip"/>;
     * -1 if none. Angles and distances are flat (height does not count).
     */
    public static int Choose(IReadOnlyList<LockCandidate> candidates, Vector3 player, Vector3 viewFront,
        ISet<int> skip = null)
    {
        var front = viewFront with { Y = 0f };
        front = front.LengthSquared() > 1e-6f ? Vector3.Normalize(front) : -Vector3.UnitZ;
        int best = -1;
        float bestCos = float.NegativeInfinity, bestDistance = float.PositiveInfinity;
        foreach (var c in candidates)
        {
            if (skip != null && skip.Contains(c.NpcId)) continue;
            var to = (c.Position - player) with { Y = 0f };
            float d = to.Length();
            if (d > LockRange) continue;
            float cos = d < 1e-3f ? 1f : Vector3.Dot(to / d, front);
            if (cos > bestCos + 1e-4f || (MathF.Abs(cos - bestCos) <= 1e-4f && d < bestDistance))
            {
                best = c.NpcId;
                bestCos = cos;
                bestDistance = d;
            }
        }
        return best;
    }


    private static float _flatDistance(Vector3 a, Vector3 b) => ((a - b) with { Y = 0f }).Length();
}


/**
 * KAR-603: the walking player's lock, for the fight HUD, the test verbs and anything else that asks;
 * WalkController keeps it up to date every logical frame and clears it when it deactivates.
 * Logical thread only.
 */
public static class PlayerLockOn
{
    /** The locked NPC; negative when not locked. */
    public static int TargetId { get; private set; } = -1;

    public static Vector3? TargetPosition { get; private set; }

    public static void Set(int targetId, Vector3? position)
    {
        TargetId = position.HasValue ? targetId : -1;
        TargetPosition = position;
    }

    public static void Clear() => Set(-1, null);
}
