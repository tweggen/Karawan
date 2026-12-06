namespace nogame.characters.citizen;


/**
 * TALE S4b (KAR-541; docs/tale/plans/proposed/TALE-S4B-CONFRONTATION.md §2.7): what a
 * confrontation reports, as plain events a game script can expect. Dependency-free so the
 * tests can link it (TestVerbsTests.NoVerbEventLiesBelowAnother scans these names).
 */
public static class ConfrontEvents
{
    /** Code: the attacker's npc id. */
    public const string Started = "tale.confront.started";
    /** Code: the attacker's npc id, as it strikes (B-b). */
    public const string Strike = "tale.confront.strike";
    /** Code: "&lt;npc id&gt;:&lt;punch no&gt;" - a punch of the player's that landed on the attacker (B-c). */
    public const string Hit = "tale.confront.hit";
    /** Code: "&lt;npc id&gt;:&lt;reason&gt;" - knockout, fled, distance, ship, crash, timeout, blocked, purged. */
    public const string Ended = "tale.confront.ended";

    /** B-c: the walking player threw a punch; code: the punch number (WalkController). */
    public const string PlayerPunch = "player.punch";
    /** B-b: code: the damage of a strike that landed on the player. */
    public const string PlayerHit = "player.hit";
    /** B-b: code: "walk" or "ship" - where the player was knocked out. */
    public const string PlayerKnockedOut = "player.knockedOut";

    public const string ReasonFled = "fled";
    public const string ReasonKnockout = "knockout";
    public const string ReasonDistance = "distance";
    public const string ReasonShip = "ship";
    public const string ReasonTimeout = "timeout";
    public const string ReasonBlocked = "blocked";
    public const string ReasonPurged = "purged";
    /** A vehicle hit the attacker (it falls: recover) - also the player's ship appearing on it. */
    public const string ReasonCrash = "crash";


    public static void Push(string type, string code)
    {
        try { engine.I.Get<engine.news.EventQueue>().Push(new engine.news.Event(type, code)); }
        catch (System.Exception) { /* no event queue (unit tests): nobody listens */ }
    }
}
