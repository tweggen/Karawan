namespace nogame.modules.story;

/**
 * KAR-511: when a select key may choose in a narration node.
 *
 * One press of E opened a conversation (as &lt;interact&gt;, ANearbyBehavior) and chose in it, because
 * the narration took the same press - or its auto-repeat - as "select": the first line was
 * skipped or option 1 of a menu was picked before it could be read ("I'll get it." on a request
 * NPC). A select now counts only once the key was released since the node appeared. Should a
 * release ever be swallowed elsewhere, a press RearmSeconds after the node appeared counts too
 * (auto-repeat never waits that long without a release in between - it does not release).
 * Pure, so it is testable; Narration feeds it.
 */
public sealed class NarrationSelectGate
{
    public const double RearmSeconds = 3.0;

    private bool _held;
    private bool _armed = true;
    private double _shownAt;

    /** A select key went down or up (tracked even while no narration runs). */
    public void OnSelectKey(bool pressed)
    {
        _held = pressed;
        if (!pressed) _armed = true;
    }

    /** A node appeared at <paramref name="now"/> seconds: a key still held from before must be let go first. */
    public void OnShown(double now)
    {
        _armed = !_held;
        _shownAt = now;
    }

    /** A select press at <paramref name="now"/>: true if it chooses; false if it is swallowed. */
    public bool TrySelect(double now)
    {
        if (!_armed && now - _shownAt >= RearmSeconds) _armed = true;
        if (!_armed) return false;
        _armed = false;   // one press, one select
        return true;
    }
}
