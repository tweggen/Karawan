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
 *   - KAR-604, on touch: no press. Auto locks the first attacker (and the next once it is down),
 *     and Select takes the participant a tap picked (PickOnScreen, ToScreen).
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


    /*
     * KAR-604 (combat C5, plan §2.5): on touch the lock is automatic. The participants in the order
     * they first became candidates - the first attacker of a fight first.
     */
    private readonly List<int> _seen = new();


    /**
     * KAR-604: once a frame on touch, before Check. Keeps the order in which candidates appeared;
     * when nothing is locked, locks the earliest-seen candidate within LockRange - the first
     * attacker, and after it went down the next one still fighting. Returns the target, or -1.
     */
    public int Auto(IReadOnlyList<LockCandidate> candidates, Vector3 player)
    {
        _seen.RemoveAll(id => !_contains(candidates, id));
        foreach (var c in candidates)
            if (!_seen.Contains(c.NpcId)) _seen.Add(c.NpcId);
        if (IsLocked) return TargetId;
        foreach (int id in _seen)
        {
            foreach (var c in candidates)
            {
                if (c.NpcId != id || _flatDistance(c.Position, player) > LockRange) continue;
                TargetId = id;
                _visited.Clear();
                return id;
            }
        }
        return -1;
    }


    /**
     * KAR-604: the player tapped <paramref name="npcId"/>: lock it if it is a candidate within
     * ReleaseRange. Returns whether the lock is on it now.
     */
    public bool Select(int npcId, IReadOnlyList<LockCandidate> candidates, Vector3 player)
    {
        foreach (var c in candidates)
        {
            if (c.NpcId != npcId || _flatDistance(c.Position, player) > ReleaseRange) continue;
            TargetId = npcId;
            _visited.Clear();
            return true;
        }
        return false;
    }


    /** KAR-604: a tap further than this from an NPC's screen point (in screen heights) picks nothing. */
    public const float TapRadius = 0.1f;


    /**
     * KAR-604: which NPC a tap at <paramref name="tap"/> picks: the one whose screen point is
     * nearest, within <paramref name="radius"/>; -1 if none. Screen points run 0..1 across and
     * down the screen; <paramref name="aspect"/> (width / height) makes the distance round, so the
     * radius is a share of the screen's height.
     */
    public static int PickOnScreen(IReadOnlyList<(int NpcId, Vector2 Screen)> points, Vector2 tap, float aspect,
        float radius = TapRadius)
    {
        int best = -1;
        float bestDistance = radius;
        foreach (var (id, at) in points)
        {
            float d = new Vector2((at.X - tap.X) * aspect, at.Y - tap.Y).Length();
            if (d > bestDistance) continue;
            best = id;
            bestDistance = d;
        }
        return best;
    }


    /**
     * KAR-604: where a world point shows on screen, 0..1 across and down within the camera's
     * window <paramref name="ul"/>..<paramref name="lr"/> (Camera3.UL/LR); null behind the camera.
     * The same mapping as ClickableHandler's.
     */
    public static Vector2? ToScreen(Vector3 world, Matrix4x4 view, Matrix4x4 projection, Vector2 ul, Vector2 lr)
    {
        var clip = Vector4.Transform(new Vector4(world, 1f), view * projection);
        if (clip.W <= 1e-4f) return null;
        var size = lr - ul;
        return ul + new Vector2((clip.X / clip.W + 1f) * size.X / 2f, (-clip.Y / clip.W + 1f) * size.Y / 2f);
    }


    private static bool _contains(IReadOnlyList<LockCandidate> candidates, int id)
    {
        foreach (var c in candidates)
            if (c.NpcId == id) return true;
        return false;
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

    public static void Clear()
    {
        Set(-1, null);
        lock (_lo) _tap = null;
    }


    private static readonly object _lo = new();
    private static Vector2? _tap;


    /**
     * KAR-604: a tap on the screen (0..1 across and down) that may pick a fight participant to lock.
     * Input side (WalkTouchButton); WalkController takes it in its next frame and does the picking.
     */
    public static void RequestTap(Vector2 screen)
    {
        lock (_lo) _tap = screen;
    }


    public static bool TakeTap(out Vector2 screen)
    {
        lock (_lo)
        {
            screen = _tap ?? default;
            bool had = _tap.HasValue;
            _tap = null;
            return had;
        }
    }
}
