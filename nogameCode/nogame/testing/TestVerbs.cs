using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Numerics;
using engine.tale;

namespace nogame.testing;


/**
 * The pure half of the test verbs (KAR-531; TestVerbsModule does them): their event names, and
 * what needs no game - parsing a code, matching an NPC to a selector, the value test.tale.need
 * gives a property. Separate so xUnit can link it.
 */
public static class TestVerbs
{
    /**
     * "x,y,z", or (KAR-566, S6) a selector: the ship 40 m from that NPC, toward its city's centre; or
     * (KAR-567) "city:next": above the centre of the nearest other city. KAR-567: reports Teleported
     * "&lt;cluster or -1&gt;" once the player is there - the beam is queued on the logical thread, behind
     * whatever a city's NPCs queue there, so it can land seconds later - or fails after TeleportWaitSeconds.
     */
    public const string Teleport = "test.player.teleport";
    public const string Teleported = "test.player.teleported";
    public const float TeleportWaitSeconds = 60f;
    /** How near (horizontal metres) the player must be to the target to count as arrived. */
    public const float TeleportArrivedMetres = 30f;
    public const string Mode = "test.player.mode";
    /*
     * Not "test.player.mode.done": SubscriptionManager delivers an event to every subscriber of a
     * prefix of its path, so the Mode handler took its own report for a new request and pushed it
     * again - an endless event pass that stopped every frame after the first walk.
     */
    public const string ModeDone = "test.player.inMode";
    public const string TalkTo = "test.tale.talkTo";
    public const string Talking = "test.tale.talking";
    public const string Arrive = "test.quest.arrive";
    public const string Need = "test.tale.need";
    /** KAR-529: two standing NPCs 5-12.5 m apart; the player near A, then near B. Reports PairReady "A,B". */
    public const string Pair = "test.tale.pair";
    public const string PairReady = "test.tale.pairReady";
    /** KAR-529: click the prompt that shows, as a finger or the mouse does; reports Talking, or fails naming both NPCs. */
    public const string Click = "test.tale.click";
    public const float PairMin = 5f, PairMax = 12.5f, PairWaitSeconds = 40f;
    /** KAR-573: how long a held pair stands (test state) - long enough for the click and the talk. */
    public const float PairHoldSeconds = 90f;

    /**
     * KAR-541 (S4b): walk the player up to an NPC, facing it, within punching reach; a fighting
     * role's fear is pinned (storylets raise it before the player arrives), and (KAR-590) its TALE
     * health set to full, so its fight health starts at exactly the style's. Reports Approached.
     */
    public const string Approach = "test.tale.approach";
    public const string Approached = "test.tale.approached";
    /**
     * KAR-588: the approach selector "police:make" - declared test state (rule c024cefd): an NPC not in
     * a gang, with another ready NPC between DeputyMinDistance and DeputyMaxDistance of it; both become
     * police officers (role authority). Officers are rare, and which ones stand near each other differs
     * between runs. The approach then walks up to the first.
     */
    public const string PoliceMakeSelector = "police:make";
    /** Far enough that the player's punch reaches the approached officer only; well inside police backup range (40 m). */
    public const float DeputyMinDistance = 3f, DeputyMaxDistance = 30f;
    /**
     * KAR-590: what the fight HUD shows over the NPC approached last (or "npc:&lt;id&gt;"). Reports
     * HudIs "&lt;npc&gt;|&lt;label text&gt;|&lt;fight health&gt;/&lt;max&gt;|&lt;gauge&gt;|you &lt;player gauge&gt;", or
     * "&lt;npc&gt;|none|you &lt;player gauge&gt;" with no label; the player's gauge is "none" while its bar is hidden.
     */
    public const string Hud = "test.fight.hud";
    public const string HudIs = "test.fight.hudIs";
    /**
     * KAR-541 (S4b T2): give the nearest ready NPC of a fighting role a grudge - trust 0, hit_me,
     * fear pinned - and bring the player within its reach. Made-up state, like Need; the
     * confrontation itself is the game's. Reports Provoked.
     */
    public const string Provoke = "test.tale.provoke";
    /** KAR-548: set the player's cash (setup: the game starts at 0). Reports CashIs "&lt;cash&gt;". */
    public const string SetCash = "test.player.setCash";
    public const string CashIs = "test.player.cashIs";
    /**
     * KAR-572: the player's health - with a number, set it first; without, report it. Reports
     * HealthIs "&lt;health&gt;" (getting into the ship must not cost any). KAR-596: setting it also
     * forgets the last hit, and the log line names the last hit since then - what took the health.
     */
    public const string Health = "test.player.health";
    public const string HealthIs = "test.player.healthIs";
    /**
     * KAR-593: the player's flasks. Reports FlasksAre "&lt;charges&gt;/&lt;max&gt;". The drink itself is
     * the drink action, as a player presses it (input.button.pressed "&lt;drink&gt;").
     */
    /**
     * KAR-582: how far the play camera is from the player. Reports DistanceIs "&lt;metres&gt;"
     * (straight line, invariant culture, one decimal), or "none" without a camera or player.
     * KAR-597: with "&lt;min&gt; &lt;max&gt;" it waits up to CameraSettleSeconds for the distance to come
     * within that range first - the camera eases in, and slower under load (two world generations
     * in CI) - then reports it, in range or not.
     */
    public const string CameraDistance = "test.camera.distance";
    public const string CameraDistanceIs = "test.camera.distanceIs";
    public const float CameraSettleSeconds = 10f;
    public const string Flasks = "test.player.flasks";
    public const string FlasksAre = "test.player.flasksAre";
    /**
     * KAR-593: "&lt;n&gt;" cubes collected, through the same path as a cube the ship drives into
     * (FlaskModule.CollectCubes), so they earn flasks as collected ones do. Reports CubesAre
     * "&lt;NumberCubes&gt;".
     */
    public const string AddCubes = "test.player.addCubes";
    public const string CubesAre = "test.player.cubesAre";
    /**
     * KAR-548 (S4b T4): walk the player to NearGangDistance of a ready fighting-role member of a
     * criminal group whose racket is due, with no other gang member within NearGangIsolation of
     * it (so it is the one the driver sends); its fear pinned. Reports GangNear "&lt;npc&gt;".
     * KAR-609: the member is held standing (HoldSeconds, test state like the "make"), so the
     * straight walk checked at the pick is the one it walks up: walking on during the walk-in and
     * the driver's scan, one started 5.9 m from the player and met a rising step the check never saw.
     */
    public const string NearGang = "test.tale.nearGang";
    public const string GangNear = "test.tale.gangNear";
    public const float NearGangDistance = 5f, NearGangIsolation = 12f;
    /** KAR-559: no NPC holding a grudge within this of the gang member - the driver would send it first (grudge before racket). The driver's reach plus the stand-off. */
    public const float NearGangGrudgeFree = 30f;
    public const string Provoked = "test.tale.provoked";
    /**
     * KAR-551: "off" - no NPC traffic from now on: the car spawner's densities go to 0 and every
     * living car is terminated through its spawn operator. A fight in the street ends the moment
     * any vehicle touches the attacker (crash) - measured, a passing car ended a scripted fight
     * in 1 of ~25 runs. Reports TrafficStopped "&lt;cars removed&gt;". KAR-597: it stays off - a sweep
     * every 0.5 s removes any car that lands later (a spawn in flight when traffic went off).
     */
    /**
     * KAR-576: the walker steps into the way of the nearest moving car, a few metres ahead of it
     * on its path, and waits to be hit - up to InFrontOfCarTries cars. Reports HitByCar
     * "&lt;health&gt;" once health has dropped.
     */
    public const string InFrontOfCar = "test.player.inFrontOfCar";
    public const string HitByCar = "test.player.hitByCar";
    public const int InFrontOfCarTries = 5;


    /**
     * KAR-607: "off" - no gang walks up to offer protection or comes to enforce it for the rest of the
     * run (RacketBook.Suspended): declared test state (rule c024cefd) for a script whose walk-up must
     * be another NPC's - a racket near the start otherwise walks up first. Reports RacketsAre "off".
     */
    public const string Rackets = "test.tale.rackets";
    public const string RacketsAre = "test.tale.racketsAre";
    public const string Traffic = "test.world.traffic";
    public const string TrafficStopped = "test.world.trafficStopped";
    /**
     * KAR-598: toggles the map as the &lt;map&gt; key does - it pushes nogame.modules.map.toggleMap, the
     * event the key resolves to: the minimap opens fullscreen, centred on the player and staying
     * there; fullscreen goes back to the minimap. Reports MapToggled.
     */
    public const string ToggleMap = "test.ui.toggleMap";
    public const string MapToggled = "test.ui.mapToggled";
    /**
     * KAR-541: the player punches - faces the NPC last approached (or "npc:&lt;id&gt;"), presses
     * the attack action (&lt;attack&gt;, KAR-586) and releases it 0.2 s later (released in the same frame, the punch is lost) - up
     * to PunchTries times, 0.6 s apart, until the NPC reports the hit, as a player tries again.
     * Reports Punched "&lt;hits&gt;" (0 if none landed). A punch at an NPC standing below the
     * walking floor passes over it (KAR-544) - test.tale.approach picks level spots.
     * KAR-592: refills the player's stamina before each try, as every walking verb does before it
     * walks - no game script depends on stamina (owner D10).
     */
    public const string Punch = "test.player.punch";
    public const string Punched = "test.player.punched";
    public const int PunchTries = 3;
    /**
     * KAR-601 (combat C2): the player dodges - taps the run control (&lt;run&gt;, pressed and
     * released DodgeTapSeconds later), as a player does. Code "strike": waits for the next
     * tale.confront.windup and taps so the dodge starts DodgeLeadSeconds before that strike's hit
     * test - inside the dodge's invulnerable moment. Refills stamina first. Reports Dodged with the
     * metres the dash moved the player ("refused" when no dodge started).
     */
    public const string Dodge = "test.player.dodge";
    public const string Dodged = "test.player.dodged";
    public const float DodgeTapSeconds = 0.1f;
    /** A timed dodge starts this long before the strike's hit test (the invulnerable moment is 0.3 s). */
    public const float DodgeLeadSeconds = 0.15f;
    /** How long "strike" waits for a wind-up (seconds). */
    public const float DodgeWaitSeconds = 10f;
    /**
     * KAR-602 (combat C3): the player blocks, as a player does - presses or releases the block
     * control (&lt;block&gt;, the right mouse button). Code "on" refills stamina, presses and holds
     * it, and reports BlockIs "on" once the guard is up; "off" releases it and reports "off".
     * "parry" waits for the next tale.confront.windup, presses so that the block starts
     * ParryLeadSeconds before that strike's hit test - inside the parry window - releases it
     * ParryHoldSeconds later and reports "parry".
     */
    /**
     * KAR-603 (combat C4): the player presses lock-on as a player does - the &lt;lockon&gt; control
     * (the middle mouse button), pressed and released. Reports LockedOn with the locked NPC id once
     * the player faces it (within LockOnFacingDegrees) and the fight HUD marks it - or "off" when
     * the press released the lock (or none was there to lock) - within LockOnWaitSeconds; fails
     * otherwise, saying which of the three did not happen. Code "state" presses nothing and reports
     * the lock as it stands LockOnStateDelaySeconds later (an NPC's id or "off") - the lock's
     * release and an event such as tale.confront.down come in no guaranteed order.
     */
    public const string LockOn = "test.player.lockOn";
    public const float LockOnStateDelaySeconds = 0.2f;
    public const string LockedOn = "test.player.lockedOn";
    public const float LockOnFacingDegrees = 25f;
    public const float LockOnWaitSeconds = 2f;
    /**
     * KAR-604 (combat C5): the touch controls. Code "on" turns them on as a touch device has them
     * (debug.option.forceTouchInterface) and reports TouchIs "on" - inject it before entering walk
     * mode, which builds the on-foot buttons and turns on the automatic lock. The headless game has
     * no fingers, so TouchButton presses a button as a finger does: code "&lt;texture&gt;:down" or
     * ":up" (e.g. "but_block.png:down") calls that on-screen button's click factory - the button
     * WalkTouchButton built - pushes the event it makes and reports TouchButtonIs with that event's
     * "type:code". Refills stamina on a press (no script depends on stamina).
     */
    public const string Touch = "test.touchControls";
    public const string TouchIs = "test.touchControlsAre";
    public const string TouchButton = "test.touchButton";
    public const string TouchButtonIs = "test.touchButtonIs";
    public const string Block = "test.player.block";
    public const string BlockIs = "test.player.blockIs";
    /** A timed parry's block starts this long before the strike's hit test (the window is 0.2 s). */
    public const float ParryLeadSeconds = 0.15f;
    public const float ParryHoldSeconds = 0.25f;
    /** test.tale.approach picks an NPC standing within this of the walking floor (metres). */
    public const float LevelTolerance = 0.3f;
    /** The fear a test pins: a fresh drifter or hustler's (0.10-0.20). */
    public const float PinnedFear = 0.15f;
    /** Where the player stands to punch (metres in front of the NPC), and to be met over a grudge. */
    public const float PunchReach = 0.8f, ProvokeDistance = 8f;


    /**
     * KAR-529: how far beyond A, away from B, the player first stands: B out of the 12 m talking
     * range (13 m from it), A within it - which needs A and B PairMin..PairMax apart.
     */
    public static float PairFirstOffset(float distanceAB) => Math.Clamp(13f - distanceAB, 1.5f, 8f);
    public const string Needs = "test.tale.needs";
    /**
     * KAR-554 (TALE S5-a, plan §3.6): the opportunity scan around the player as an event - over the
     * materialised NPCs, or with code "schedule" over the NPCs their schedules put on the street.
     * Reports Opportunities "&lt;total&gt; request &lt;a&gt; approach &lt;b&gt; situation &lt;c&gt; hook &lt;d&gt;";
     * each item and its source is traced under debug.category.taleentity. With code "surfaced"
     * (S5-b, KAR-555) it reports the surfacing budget's last choice instead:
     * "surfaced &lt;s&gt; latent &lt;l&gt; at &lt;level&gt;".
     */
    public const string Opportunities = "test.tale.opportunities";
    public const string OpportunitiesFound = "test.tale.opportunitiesFound";

    /** The code OpportunitiesFound carries for the budget's choice ("surfaced"). */
    public static string SurfacingCode(engine.tale.SurfacingReading r) =>
        $"surfaced {r.Surfaced.Count} latent {r.Latent.Count} at {engine.tale.PlayerStandingLevel.Name(r.Level)}";

    /**
     * KAR-555 (TALE S5-b, plan §3.6): set the player's standing level for every reader (dialogue props,
     * the surfacing mix, the pane) - "anonymous", "recognised", "connected", "entangled" - or with
     * "measured" go back to the measured level. A test override, never saved, cleared on load.
     * Reports StandingIs with the level now in force ("measured" when cleared).
     */
    public const string Standing = "test.player.standing";
    public const string StandingIs = "test.player.standingIs";

    /** The level a Standing code names; null for "measured"; false when unknown. */
    public static bool TryParseStanding(string code, out engine.tale.StandingLevel? level)
    {
        level = null;
        switch ((code ?? "").Trim().ToLowerInvariant())
        {
            case "measured": return true;
            case "anonymous": level = engine.tale.StandingLevel.Anonymous; return true;
            case "recognised": level = engine.tale.StandingLevel.Recognised; return true;
            case "connected": level = engine.tale.StandingLevel.Connected; return true;
            case "entangled": level = engine.tale.StandingLevel.Entangled; return true;
            default: return false;
        }
    }

    /**
     * KAR-556 (TALE S5-c, plan §3.6): "&lt;selector&gt; &lt;trust&gt;" - the NPC knows the player at that
     * trust, through TaleManager.ApplyPlayerTrust with the delta from its current value (FirstContact,
     * 0.15, for an NPC who does not know the player yet). The selector is one of Matches' or "need",
     * the NPC test.tale.need gave a need last. Reports Knows "&lt;npc&gt;:&lt;trust&gt;".
     * KAR-566 (S6-a): "&lt;selector&gt; &lt;trust&gt; &lt;count&gt;" makes that many NPCs know the player: the
     * selected one, its group's other members, then the nearest NPCs of its city - so the result does
     * not depend on group sizes (rule c024cefd). One Knows per NPC; "known" names the selected one.
     * KAR-567 (S6-b): with a count of 2 or more, an NPC in no group of two first forms one with its
     * nearest NPC (declared test state), so the known NPCs always include two members of one group.
     */
    public const string Know = "test.tale.know";
    public const string Knows = "test.tale.knows";
    /**
     * KAR-556: "&lt;selector&gt; &lt;metres&gt;" - the player walks in (KAR-538) to that distance of a
     * materialised NPC, facing it, without talking. Selectors as for Know. Reports WalkedNear "&lt;npc&gt;".
     */
    public const string WalkNear = "test.player.walkNear";
    public const string WalkedNear = "test.player.walkedNear";
    /**
     * KAR-591: "&lt;metres&gt;" - the player walks in (KAR-538) to that horizontal distance of the nearest
     * polytope placed so far, on the floor, facing it. Reports WalkedToRest "&lt;rest point id&gt;".
     */
    public const string WalkToRest = "test.player.walkToRest";
    public const string WalkedToRest = "test.player.walkedToRest";
    /**
     * KAR-591: the saved rest point (GameState.LastRestPoint). Reports RestPointIs "none", or
     * "&lt;id&gt;|&lt;metres&gt;" - the player's horizontal distance to its ball (where it stands now, if
     * placed this session).
     */
    public const string RestPoint = "test.player.restPoint";
    public const string RestPointIs = "test.player.restPointIs";
    /** The selector Know and WalkNear take for the NPC test.tale.need picked last. */
    public const string LastNeedSelector = "need";
    /** KAR-557: the selector for the NPC test.tale.know picked last. */
    public const string LastKnownSelector = "known";
    /** KAR-557: the selector for the speaker test.tale.pressure told last (test.tale.talkTo takes it too). */
    public const string LastToldSelector = "told";
    /**
     * KAR-557 (TALE S5-d, plan §3.6): "&lt;subject&gt; [by &lt;aggressor&gt;] [tell &lt;speaker&gt;]" -
     * declared pressure: a demand_protection record against the subject (by the aggressor, or by
     * nobody known), and with tell the speaker - an NPC ready to talk, other than the two, with no
     * offer of its own and a script that can tell a rumour - trusts the subject 0.5, so it knows of it without sharing a group
     * (rule c024cefd). Selectors as for Know, plus "any:". Reports Pressed "&lt;subject&gt;:&lt;speaker or -1&gt;".
     */
    public const string Pressure = "test.tale.pressure";
    public const string Pressed = "test.tale.pressed";
    /**
     * KAR-563 (TALE S5-e, plan §11.7): "&lt;asker&gt; &lt;rival&gt;" - declared war. The asker (an NPC ready
     * to talk whose script can ask to take sides) and the rival (one ready to talk whose script can say
     * it found out) each form a new authored group with the nearest other NPC; the groups are at war
     * (tension 1.0). The player is known to the asker at 0.35 (it passes the gate) and to the other
     * three at 0.29 (they like the player, but neither the asker's mate nor the rival asks: below the
     * gate's 0.30, and members at 0.35 and 0.29 give a group standing of 0.13, below its 0.15). The
     * rival's side is of roles that do not fight, so no grudge cuts into a script's dialogue (the grudge
     * is xUnit's); the asker may fight (KAR-564: a drive's raider is a drifter). The rival's hangout is
     * moved at least WarHangoutDistance from the asker, so a drive there is a drive. Selectors as for
     * Know, plus "any:". Reports WarReady "&lt;asker&gt;,&lt;rival&gt;"; afterwards the selectors "asker" and
     * "rival" name them.
     */
    public const string War = "test.tale.war";
    public const string WarReady = "test.tale.warReady";
    public const string LastAskerSelector = "asker";
    /** KAR-564: the rival's hangout is at least this far from the asker (metres; a drive needs 150). */
    public const float WarHangoutDistance = 200f;
    public const string LastRivalSelector = "rival";
    /** KAR-565: the selector for the NPC the running request quest follows (a fight's target). test.player.punch takes it too. */
    public const string FightTargetSelector = "target";
    /** KAR-563: "&lt;selector&gt; &lt;type&gt;" - the take-sides ask the NPC makes, when it can (a test override). Reports SideIs "&lt;npc&gt;:&lt;type&gt;". */
    public const string Side = "test.tale.side";
    public const string SideIs = "test.tale.sideIs";
    /** KAR-563: "&lt;selector&gt;" - the asker's secret leaks now, to its group's rival; the game reports tale.side.foundOut. */
    public const string Leak = "test.tale.leak";

    /**
     * KAR-566 (TALE S6-a, plan §3.6): "&lt;days&gt; [cluster]" - the away stamp of that city (default: the
     * city the player left last) moves back by that many game days. Declared test state; the game
     * clock stays. Reports AwayIs "&lt;cluster&gt; &lt;days away&gt;". KAR-567: the city's hearsay of the
     * player ages by as many days (TaleManager.AgePlayerHearsay) - else it stays fresh, and the NPCs
     * who only heard of the player keep the city Recognised as no real absence would.
     */
    public const string Away = "test.tale.away";
    public const string AwayIs = "test.tale.awayIs";
    /**
     * KAR-566: the player's city and its measured standing level. Reports ClusterIs
     * "&lt;index&gt; &lt;level&gt; true", or "&lt;index&gt; - false" while the city is not populated (-1 between
     * cities). Match it with codeMatches.
     * KAR-567 (S6-b): "[here|left] [populated|depopulated]" - "left" names the city the player left
     * last instead of the one under the player; with a state, the verb waits (polling once a second,
     * up to ClusterWaitSeconds) until the city is in it, then reports - on a timeout, as it is.
     */
    public const string Cluster = "test.tale.cluster";
    public const string ClusterIs = "test.tale.clusterIs";
    /** KAR-567: how long test.tale.cluster waits for a city to (de)populate: its fragments go, then a 60 s grace. */
    public const float ClusterWaitSeconds = 180f;

    /** KAR-566: "&lt;selector&gt;" - reads an NPC's trust in the player. Reports TrustIs "&lt;npc&gt;:&lt;trust&gt;" or "&lt;npc&gt;:-". */
    public const string Trust = "test.tale.trust";
    public const string TrustIs = "test.tale.trustIs";

    /** test.tale.know's code: "&lt;selector&gt; &lt;trust&gt; [count]" (count at least 1, default 1); false when malformed. */
    public static bool TryParseKnow(string code, out string selector, out float trust, out int count)
    {
        selector = null;
        trust = 0f;
        count = 1;
        var parts = (code ?? "").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 2 or > 3) return false;
        if (!float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out trust)) return false;
        if (parts.Length == 3 && (!int.TryParse(parts[2], out count) || count < 1)) return false;
        selector = parts[0];
        return true;
    }

    /** test.tale.away's code: "&lt;days&gt; [cluster]" (cluster -1 when not given); false when malformed. */
    public static bool TryParseAway(string code, out float days, out int cluster)
    {
        days = 0f;
        cluster = -1;
        var parts = (code ?? "").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 1 or > 2) return false;
        if (!float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out days) || days < 0f) return false;
        if (parts.Length == 2 && (!int.TryParse(parts[1], out cluster) || cluster < 0)) return false;
        return true;
    }

    /**
     * test.tale.cluster's code: "[here|left] [populated|depopulated]" in any order. <paramref name="left"/>
     * names the city left last; <paramref name="wantPopulated"/> is null without a state. False when malformed.
     */
    public static bool TryParseCluster(string code, out bool left, out bool? wantPopulated)
    {
        left = false;
        wantPopulated = null;
        foreach (var part in (code ?? "").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            switch (part)
            {
                case "here": left = false; break;
                case "left": left = true; break;
                case "populated": wantPopulated = true; break;
                case "depopulated": wantPopulated = false; break;
                default: return false;
            }
        }
        return true;
    }

    /** KAR-567 (S6-b): test.player.teleport's selector for the nearest city other than the player's. */
    public const string NextCitySelector = "city:next";

    /** KAR-567: how high above a city's centre (its Pos, on its ground) the ship arrives there. */
    public const float CityArrivalHeight = 20f;

    /**
     * The nearest city to <paramref name="player"/> other than <paramref name="current"/> (-1: none), by its
     * centre; -1 when there is none.
     */
    public static int NearestOtherCity(System.Collections.Generic.IEnumerable<(int Index, Vector3 Centre)> cities,
        Vector3 player, int current)
    {
        int best = -1;
        float bestD = float.MaxValue;
        foreach (var (index, centre) in cities)
        {
            if (index == current) continue;
            float d = Vector2.DistanceSquared(new Vector2(centre.X, centre.Z), new Vector2(player.X, player.Z));
            if (d < bestD || (d == bestD && index < best))
            {
                best = index;
                bestD = d;
            }
        }
        return best;
    }

    /** The code ClusterIs carries. */
    public static string ClusterCode(int cluster, engine.tale.StandingLevel? level) =>
        level is { } l ? $"{cluster} {engine.tale.PlayerStandingLevel.Name(l)} true" : $"{cluster} - false";

    /**
     * Where test.player.teleport with a selector puts the ship: <paramref name="metres"/> from the NPC,
     * toward its city's centre, so the ship lands inside the city (a beam just outside would read as
     * "between cities"). The height is the NPC's.
     */
    public static Vector3 TowardCentre(Vector3 npc, Vector3 centre, float metres)
    {
        var d = new Vector3(centre.X - npc.X, 0f, centre.Z - npc.Z);
        float len = d.Length();
        if (len < 0.001f) return npc + new Vector3(metres, 0f, 0f);
        return npc + d / len * Math.Min(metres, len);
    }

    /** "&lt;a&gt; &lt;b&gt;": two selectors; false when malformed. */
    public static bool TryParsePair(string code, out string a, out string b)
    {
        a = b = null;
        var parts = (code ?? "").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2) return false;
        (a, b) = (parts[0], parts[1]);
        return true;
    }

    /** test.tale.pressure's code, parsed; false when malformed. */
    public static bool TryParsePressure(string code, out string subject, out string by, out string tell)
    {
        subject = by = tell = null;
        var parts = (code ?? "").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || parts.Length % 2 == 0) return false;
        subject = parts[0];
        for (int i = 1; i < parts.Length; i += 2)
        {
            switch (parts[i])
            {
                case "by" when by == null: by = parts[i + 1]; break;
                case "tell" when tell == null: tell = parts[i + 1]; break;
                default: return false;
            }
        }
        return true;
    }

    /** "&lt;selector&gt; &lt;number&gt;" (invariant decimals); false when malformed. */
    public static bool TryParseSelectorNumber(string code, out string selector, out float number)
    {
        selector = null;
        number = 0f;
        var parts = (code ?? "").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2) return false;
        if (!float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out number)) return false;
        selector = parts[0];
        return true;
    }

    /**
     * KAR-573: how many materialised TALE NPCs stand on their floor, and how many are sunk below
     * it (feet more than SunkBelow under the built surface or, without one, the terrain walking
     * height). Reports FeetMeasured "&lt;npcs&gt; sunk &lt;n&gt; worst &lt;metres&gt;".
     */
    public const string Feet = "test.tale.feet";
    public const string FeetMeasured = "test.tale.feetMeasured";

    /** Feet this far below the floor count as sunk (metres). */
    public const float SunkBelow = 0.3f;

    /**
     * KAR-580: how far from a pedestrian lane's centre line a walker on it may be - the widest
     * NPC pavement offset (NpcWalkStyle) and a margin.
     */
    public const float LaneReach = NpcWalkStyle.MaxSidewalkOffset + 0.5f;


    /**
     * KAR-580: the floor of a walker's feet from the pedestrian lanes around them - the LOWEST
     * walking height, at the point beside the feet, of any lane whose centre line is within
     * <paramref name="reach"/> of them in plan; null when none is. A walker keeps up to 2 m in
     * from the kerb, so near a block corner it can be nearer the other edge's lane than its own.
     * Where the two edges climb differently that other lane is higher: NPCs walking the start
     * triangle's sloped pavement at their own lane's height read 0.28-0.47 m "sunk" against the
     * flat lane beside it, while the built surface was 0.06-0.21 m above them. Sunk means below
     * every lane the walker could be on.
     */
    public static float? LowestLaneFloor(IEnumerable<builtin.modules.satnav.desc.NavLane> lanes, Vector3 feet, float reach)
    {
        float? lowest = null;
        var p = new Vector2(feet.X, feet.Z);
        foreach (var lane in lanes)
        {
            if (lane?.Start == null || lane.End == null) continue;
            if (!lane.AllowedTypes.HasFlag(engine.navigation.TransportationType.Pedestrian)) continue;
            var a = new Vector2(lane.Start.Position.X, lane.Start.Position.Z);
            var ab = new Vector2(lane.End.Position.X, lane.End.Position.Z) - a;
            float l2 = Vector2.Dot(ab, ab);
            float t = l2 > 1e-6f ? Math.Clamp(Vector2.Dot(p - a, ab) / l2, 0f, 1f) : 0f;
            if (Vector2.Distance(p, a + ab * t) > reach) continue;
            float y = builtin.modules.satnav.desc.NavJunction.WalkingHeightOf(
                float.Lerp(lane.Start.GroundHeight, lane.End.GroundHeight, t));
            if (lowest == null || y < lowest) lowest = y;
        }
        return lowest;
    }


    /** The code FeetMeasured carries: offsets are feet minus floor (negative: below). */
    public static string FeetCode(IReadOnlyCollection<float> offsets)
    {
        int sunk = offsets.Count(o => o < -SunkBelow);
        float worst = offsets.Count > 0 ? offsets.Min() : 0f;
        return string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"{offsets.Count} sunk {sunk} worst {worst:F2}");
    }


    /**
     * KAR-569, test state (like a provoke): the NPC a selector names ("target", "npc:&lt;id&gt;")
     * stands outdoors where it is, ready to talk, for HoldSeconds. An NPC staying inside a venue
     * is hidden and has no behaviour to take a contact, so a punch there lands on nothing - a
     * fight's target that happened to be indoors made tale-sides-fight flake. Reports Held
     * "&lt;npcId&gt;".
     */
    public const string Hold = "test.tale.hold";
    public const string Held = "test.tale.held";
    public const float HoldSeconds = 60f;


    /** The code OpportunitiesFound carries for a reading. */
    public static string OpportunityCode(engine.tale.OpportunityReading r) =>
        $"{r.Items.Count} request {r.Count(engine.tale.OpportunityKind.Request)} " +
        $"approach {r.Count(engine.tale.OpportunityKind.Approach)} " +
        $"situation {r.Count(engine.tale.OpportunityKind.Situation)} hook {r.Count(engine.tale.OpportunityKind.Hook)}";

    /** "x,y,z" with invariant decimals; null when malformed. */
    public static Vector3? ParseVector(string code)
    {
        var parts = (code ?? "").Split(',');
        if (parts.Length != 3) return null;
        var v = new float[3];
        for (int i = 0; i < 3; ++i)
            if (!float.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v[i])) return null;
        return new Vector3(v[0], v[1], v[2]);
    }


    /** Does <paramref name="npcId"/> answer the selector "offer:&lt;type&gt;", "role:&lt;role&gt;" or "npc:&lt;id&gt;"? */
    public static bool Matches(string selector, int npcId, Func<int, string> roleOf, Func<int, string> offerTypeOf)
    {
        int colon = (selector ?? "").IndexOf(':');
        if (colon <= 0) return false;
        string kind = selector[..colon], value = selector[(colon + 1)..];
        return kind switch
        {
            "npc" => int.TryParse(value, out int id) && id == npcId,
            "any" => true,   // KAR-557: whoever is nearest
            "role" => roleOf(npcId) == value,
            // KAR-547: of this role (any, if empty), with a groupmate near enough to back it up (the verb checks that).
            "backed" => value.Length == 0 || value == "make" || roleOf(npcId) == value,
            "offer" => offerTypeOf(npcId) == value,
            // KAR-588: any NPC - the verb checks there is a second one near it, and makes both police.
            "police" => value == "make",
            _ => false
        };
    }


    /** A value inside <paramref name="bound"/>, clearly so: a quarter above its minimum, below its maximum. */
    public static float NeedValue(PropertyBound bound)
    {
        float hi = bound.Max ?? 1f;
        if (bound.Min.HasValue) return Math.Min(bound.Min.Value + 0.25f, (bound.Min.Value + hi) / 2f);
        return bound.Max.HasValue ? bound.Max.Value / 2f : 0.5f;
    }


    /** KAR-538: how far before the goal the walker starts, and over how many frames it walks in. */
    public const float WalkInDistance = 3f;
    public const int WalkInFrames = 12;


    /**
     * KAR-538: the walker's way into a goal: WalkInDistance before <paramref name="goal"/>, on the
     * side <paramref name="from"/> lies (any side if it stands on it), then evenly to the goal in
     * <paramref name="frames"/> steps - 0.25 m a frame, a run, never a placement.
     */
    public static System.Collections.Generic.List<Vector3> WalkInPath(Vector3 from, Vector3 goal, float distance, int frames)
    {
        var flat = new Vector3(from.X - goal.X, 0f, from.Z - goal.Z);
        var dir = flat.LengthSquared() > 1e-4f ? Vector3.Normalize(flat) : Vector3.UnitX;
        var start = goal + dir * distance;
        var path = new System.Collections.Generic.List<Vector3>(frames + 1);
        for (int i = 0; i <= frames; ++i) path.Add(Vector3.Lerp(start, goal, i / (float)frames));
        return path;
    }


    /**
     * KAR-533: does putting the player at <paramref name="to"/> keep the fragments in view? The
     * player sees the fragments around its own; a jump into another fragment shifts that window
     * and loads the new ones. Measured: the jump to an NPC 176 m away across a fragment border
     * queued ~9000 actions on the logical thread - the conversation froze (KAR-536) and twice the
     * game died in spawn code (KAR-535) - while the jump to one 172 m away inside the fragment
     * cost nothing. Fragments are indexed by rounding, as engine.joyce.Index3 does.
     */
    public static bool SameFragment(Vector3 from, Vector3 to, float fragmentSize)
        => MathF.Floor(from.X / fragmentSize + 0.5f) == MathF.Floor(to.X / fragmentSize + 0.5f)
           && MathF.Floor(from.Z / fragmentSize + 0.5f) == MathF.Floor(to.Z / fragmentSize + 0.5f);


    /**
     * Why a test cannot give an NPC this need honestly, or null when it can. Only the property part
     * is made up; "in transit" is not refused (KAR-533) because it is never faked - only an NPC
     * that really walks somewhere qualifies, which FindPlayerOffer checks.
     */
    public static string WhyNotMadeUp(PlayerRequestDefinition def)
    {
        if (def?.Need == null) return "the request has no need";
        if (def.IsGated) return def.IsTakeSides ? "it is a take-sides ask (test.tale.war)" : "it is trust-gated";
        if (def.Need.Desperation != null) return "it needs desperation, computed from several properties";
        return null;
    }
}
