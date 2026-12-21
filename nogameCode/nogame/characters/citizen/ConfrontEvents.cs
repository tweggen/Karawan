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
    /** Code: the attacker's npc id, as it starts to wind up a strike: the tell (KAR-600, combat C1). */
    public const string WindUp = "tale.confront.windup";
    /** Code: the attacker's npc id, as its arm comes forward (B-b; since KAR-600 after the wind-up). */
    public const string Strike = "tale.confront.strike";
    /** Code: "&lt;npc id&gt;:&lt;punch no&gt;" - a punch of the player's that landed on the attacker (B-c). */
    public const string Hit = "tale.confront.hit";
    /** KAR-601 (combat C2): code: the attacker's npc id - its strike missed because the player dodged. */
    public const string Dodged = "tale.confront.dodged";
    /** KAR-602 (combat C3): code: the attacker's npc id - the player's guard took its strike. */
    public const string Blocked = "tale.confront.blocked";
    /** KAR-602: code: the attacker's npc id - the player parried its strike; it staggers. */
    public const string Parried = "tale.confront.parried";
    /** KAR-602: code: the attacker's npc id - the player blocked with no stamina; the strike landed. */
    public const string GuardBroken = "tale.confront.guardBroken";
    /** KAR-602: code: "&lt;npc id&gt;:&lt;punch no&gt;" - a landed punch in a parry's stagger, double damage. */
    public const string Riposte = "tale.confront.riposte";
    /** Code: "&lt;npc id&gt;:&lt;reason&gt;" - knockout, down, fled, distance, ship, crash, timeout, blocked, purged. */
    public const string Ended = "tale.confront.ended";
    /** KAR-588: code: "&lt;npc id&gt;:&lt;encounter id&gt;:&lt;join policy&gt;" - an NPC joined the running encounter as a backup (gang, police). */
    public const string Joined = "tale.confront.joined";
    /** KAR-587: code: the npc id, as its fight health reaches 0 and it falls (FightStrategy's `down`). */
    public const string Down = "tale.confront.down";
    /** KAR-611: code: "&lt;npc id&gt;:&lt;cause&gt;" (run_over, fight) - the NPC is killed; it never gets up. */
    public const string Killed = "tale.npc.killed";
    /** KAR-611: code: the npc id - a dead NPC's body has lain long enough and is taken out of the world. */
    public const string Removed = "tale.npc.removed";
    public const string KilledByRunOver = "run_over";
    public const string KilledInFight = "fight";
    /** KAR-587: code: the npc id, as it gets up again after DownSeconds. Since KAR-611 every down kills, so it is not pushed. */
    public const string Up = "tale.confront.up";
    /** KAR-587: code: "&lt;npc id&gt;:&lt;interaction&gt;" - the outcome reported for the fight (lost_to_player, beat_player, ...). */
    public const string Outcome = "tale.confront.outcome";
    /** KAR-587: code: "&lt;npc id&gt;:&lt;part&gt;" - the routine part (activity, travel) an NPC resumed after going down. */
    public const string Resumed = "tale.confront.resumed";

    /** B-c: the walking player threw a punch; code: the punch number (WalkController). */
    public const string PlayerPunch = "player.punch";
    /** KAR-603 (combat C4): the walking player's lock changed; code: the locked NPC id, or "off" (WalkController). */
    public const string PlayerLockOn = "player.lockOn";
    /** KAR-601 (combat C2): the walking player started a dodge; code: the dodge number (WalkController). */
    public const string PlayerDodge = "player.dodge";
    /** B-b: code: the damage of a strike that landed on the player. */
    public const string PlayerHit = "player.hit";
    /** B-b: code: "walk" or "ship" - where the player was knocked out. */
    public const string PlayerKnockedOut = "player.knockedOut";

    public const string ReasonFled = "fled";
    public const string ReasonKnockout = "knockout";
    /** KAR-587: the attacker's fight health reached 0 - it went down (lost_to_player); since KAR-611 it is dead. */
    public const string ReasonDown = "down";
    public const string ReasonDistance = "distance";
    public const string ReasonShip = "ship";
    public const string ReasonTimeout = "timeout";
    public const string ReasonBlocked = "blocked";
    public const string ReasonPurged = "purged";
    /** A vehicle hit the attacker (it falls: recover) - also the player's ship appearing on it. */
    public const string ReasonCrash = "crash";


    /* KAR-548: the walk-up (plan §2.9) and the racket's payment. */
    /** "&lt;npc&gt;:&lt;kind&gt;" (WalkUpCode): kind is "racket" or "ask" (KAR-607). */
    public const string WalkUpStarted = "tale.walkup.started";
    /** "&lt;npc&gt;:&lt;kind&gt;", as WalkUpStarted. */
    public const string WalkUpTalking = "tale.walkup.talking";
    public const string WalkUpEnded = "tale.walkup.ended";
    /** "&lt;npc&gt;:&lt;amount&gt;:&lt;cashAfter&gt;" when the player pays protection. */
    public const string Paid = "tale.paid";
    /** TALE S5-e (KAR-558): "&lt;npc&gt;:&lt;rival group&gt;:&lt;amount&gt;:&lt;cashAfter&gt;" when the player pays a take-sides ask. */
    public const string SidePaid = "tale.side.paid";
    /** TALE S5-e1b (KAR-563): "&lt;asker&gt;:&lt;rival group&gt;:&lt;members who turned&gt;" when a rival finds out the player took a side. */
    public const string SideFoundOut = "tale.side.foundOut";

    public const string ReasonDone = "done";
    public const string ReasonBusy = "busy";
    public const string ReasonWalkedOff = "walked_off";
    public const string ReasonHit = "hit";


    /**
     * KAR-607: the code of tale.walkup.started and _talking - the NPC and why it walks up, so a
     * script waiting for one kind cannot be satisfied by another NPC's walk-up of another kind.
     */
    public static string WalkUpCode(int npcId, string kind) => $"{npcId}:{kind ?? "none"}";


    public static void Push(string type, string code)
    {
        try { engine.I.Get<engine.news.EventQueue>().Push(new engine.news.Event(type, code)); }
        catch (System.Exception) { /* no event queue (unit tests): nobody listens */ }
    }
}
