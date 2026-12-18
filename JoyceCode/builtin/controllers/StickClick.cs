namespace builtin.controllers;


/**
 * KAR-603 (combat C4, owner E4): a stick pressed and released without being moved is a click.
 * Pressing the right stick and moving it zooms (InputController); a press released before the stick
 * left MoveThreshold is a click, which InputController turns into the `lockon` action. The binding
 * file cannot say "on release, if the stick did not move", hence this.
 *
 * Positions are the stick's -1..1 range. Pure, so xUnit links it.
 */
public sealed class StickClick
{
    /** A stick further out than this while pressed has moved: the press zooms, it is no click. */
    public const float MoveThreshold = 0.3f;

    public bool IsPressed { get; private set; }

    private bool _moved;


    public void Press()
    {
        IsPressed = true;
        _moved = false;
    }


    /** The stick's deflection while pressed (the length of its -1..1 position). */
    public void Moved(float deflection)
    {
        if (IsPressed && deflection > MoveThreshold) _moved = true;
    }


    /** Released: true when this was a click (pressed and released without moving). */
    public bool Release()
    {
        bool click = IsPressed && !_moved;
        IsPressed = false;
        _moved = false;
        return click;
    }
}


/**
 * KAR-603: where the follow camera should look while the walking player is locked on to a target,
 * or null. The game sets it every logical frame (nogame's WalkController); FollowCameraController
 * reads it. A point rather than an entity, so the engine's camera knows nothing of fights.
 * Logical thread only.
 */
public static class CameraLockOn
{
    public static System.Numerics.Vector3? Target { get; set; }
}
