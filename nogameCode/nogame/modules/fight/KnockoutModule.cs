using System;
using System.Numerics;
using DefaultEcs;
using engine;
using engine.tale;
using static engine.Logger;

namespace nogame.modules.fight;


/**
 * TALE S4b B-b (KAR-545; docs/tale/plans/proposed/TALE-S4B-CONFRONTATION.md §2.5, owner D1): what
 * happens when the player's health reaches 0 - before this, nothing did.
 *
 * Checked once per logical frame, in one place for every source of damage (fists, vehicle
 * contacts - those only lower the number and note themselves with NoteHit). For three seconds a
 * see-through band says "You were knocked out." and, under it, what the last hit was (KAR-570:
 * a black screen hid the scene and the cause), whoever fights the player breaks off
 * (ConfrontBehavior reads IsKnockedOut), and the player gets up. On foot the attacker takes 20 % of
 * the player's cash - a mugging; in the ship nothing is taken, there is no one to take it. No game over.
 *
 * KAR-591 (owner D7): the player gets up on foot at the last polytope they rested at, beside the
 * stand, with 1000 health; the ship stays where it was. Where they fell, with 300 health, only if
 * they never rested or that rest point no longer exists (RestPoints.WakeSpot). A knockout touches no
 * TALE state beyond the mugging.
 */
public class KnockoutModule : AModule
{
    private static readonly engine.Dc _dc = engine.Dc.TaleEntity;

    /** True from the knockout until the player gets up (logical thread). */
    public static bool IsKnockedOut { get; private set; }

    /** What the last mugging took, for the outcome in TALE (B-c): the attacker and the amount. */
    public static (int NpcId, int Cash)? LastMugging { get; private set; }

    /** KAR-570: the last thing that lowered the player's health (any thread; read at the knockout). */
    private static KnockoutCause.Hit? _lastHit;
    private static readonly object _loHit = new();

    /** Note what just lowered the player's health. */
    public static void NoteHit(KnockoutCause.Hit hit)
    {
        lock (_loHit) _lastHit = hit;
        FlaskModule.NoteHit();   // KAR-593: a hit interrupts a drink
    }

    /** KAR-596: the last hit noted, without taking it (tests, debug: what took the health). */
    public static KnockoutCause.Hit? LastHit
    {
        get { lock (_loHit) return _lastHit; }
    }

    /** KAR-596: forget the last hit - a test that sets the health starts counting from there. */
    public static void ForgetHit()
    {
        lock (_loHit) _lastHit = null;
    }

    /** What the knockout screen says under its headline, for the last knockout (tests, debug). */
    public static string LastCauseText { get; private set; }

    /** KAR-570: a band across the screen, not a black screen - the scene stays visible. */
    private const uint BandFill = 0x99000000;

    private float _since;
    /** KAR-591: knocked out in the ship - the walker is put at the rest point once it is out. */
    private Vector3? _wakeOnFootAt;
    private Entity _eOverlay;
    private Entity _eCause;


    /** A short red line at the centre of the screen - a strike landed. */
    public static void Flash(string text)
    {
        try
        {
            var e = I.Get<Engine>().CreateEntity("nogame.fight.flash");
            e.Set(new engine.draw.components.OSDText(
                new Vector2(393f - 100f, 140f), new Vector2(200f, 30f),
                text, 24, 0xffffffff, 0xcc2222aa, engine.draw.HAlign.Center));
            e.Set(new engine.behave.components.Behavior(
                new builtin.tools.AutoRemoveBehavior { Lifetime = 0.4f }) { MaxDistance = short.MaxValue });
        }
        catch (Exception) { /* no engine (tests) */ }
    }


    private void _onLogicalFrame(object sender, float dt)
    {
        var gameState = nogame.modules.tale.TaleNarrationBindings.TryGetGameState();
        if (gameState == null) return;

        if (!IsKnockedOut)
        {
            if (gameState.Health > 0) return;
            _knockOut(gameState);
            return;
        }

        _since += dt;
        if (_since < ConfrontationRules.KnockoutSeconds) return;
        _getUp(gameState);
    }


    private void _knockOut(nogame.GameState gameState)
    {
        IsKnockedOut = true;
        _since = 0f;
        bool onFoot = gameState.PlayerEntity == 1;
        LastMugging = null;

        if (onFoot)
        {
            var tm = I.TryGet<TaleManager>();
            // The instigator takes it - not a backup (B-d); else whoever still fights.
            int robber = tm?.Confrontations.Instigator ?? -1;
            if (robber < 0 && tm?.Confrontations.ActiveIds() is { Count: > 0 } ids) robber = ids[0];
            if (robber >= 0 && gameState.Cash > 0)
            {
                int taken = (int)MathF.Floor(gameState.Cash * ConfrontationRules.MuggingShare);
                gameState.Cash -= taken;
                LastMugging = (robber, taken);
                Trace(_dc, $"Knocked out: NPC {robber} takes {taken} of the player's cash.");
            }
        }

        KnockoutCause.Hit? hit;
        lock (_loHit)
        {
            hit = _lastHit;
            _lastHit = null;
        }
        LastCauseText = KnockoutCause.Describe(hit);
        Trace(_dc, $"Knocked out ({(onFoot ? "on foot" : "in the ship")}): {KnockoutCause.ForLog(hit)}");

        _eOverlay = _engine.CreateEntity("nogame.fight.knockout");
        _eOverlay.Set(new engine.draw.components.OSDText(
            new Vector2(0f, 150f), new Vector2(786f, 50f),
            "You were knocked out.", 32, 0xffffffff, BandFill, engine.draw.HAlign.Center));
        _eCause = _engine.CreateEntity("nogame.fight.knockout.cause");
        _eCause.Set(new engine.draw.components.OSDText(
            new Vector2(0f, 200f), new Vector2(786f, 34f),
            LastCauseText, 18, 0xffdddddd, BandFill, engine.draw.HAlign.Center));

        nogame.characters.citizen.ConfrontEvents.Push(
            nogame.characters.citizen.ConfrontEvents.PlayerKnockedOut, onFoot ? "walk" : "ship");
    }


    private void _getUp(nogame.GameState gameState)
    {
        IsKnockedOut = false;
        _removeOverlay();

        var saved = gameState.LastRestPoint;
        string id = RestPoints.IdOf(saved);
        string clusterAtStand = null;
        if (saved != null)
            clusterAtStand = I.TryGet<engine.world.ClusterList>()?.GetClusterAt((Vector3)saved.Stand)?.IdString;
        var spot = RestPoints.WakeSpot(saved, RestPoints.PlacedStand(id), clusterAtStand);
        if (spot == null)
        {
            gameState.Health = ConfrontationRules.HealthAfterKnockout;
            string why = saved == null ? "never rested" : $"rest point {id} no longer exists";
            Trace(_dc, $"The player gets up where they fell with {gameState.Health} health ({why}).");
            nogame.characters.citizen.ConfrontEvents.Push(RestPoints.EventWoke, RestPoints.WokeWhereTheyFell);
            return;
        }

        gameState.Health = RestPoints.RestHealth;
        if (gameState.PlayerEntity == 1)
        {
            _putWalkerAt(spot.Value, gameState);
            Trace(_dc, $"The player wakes at rest point {id}, {spot.Value}, with {gameState.Health} health.");
            nogame.characters.citizen.ConfrontEvents.Push(RestPoints.EventWoke, $"rest:{id}");
            return;
        }

        // In the ship: out first, on foot; the ship stays where it is.
        _wakeOnFootAt = spot.Value;
        _wakeId = id;
        Trace(_dc, $"The player wakes at rest point {id}: getting out of the ship first.");
        I.Get<engine.news.EventQueue>().Push(new engine.news.Event(
            nogame.modules.playerhover.MainPlayModule.EventTypeGetOutOfHover, ""));
    }


    private string _wakeId;


    /** KAR-591: the walker is out of the ship - put it at the rest point it wakes at. */
    private void _onPersonActivated(engine.news.Event ev)
    {
        if (_wakeOnFootAt is not { } spot) return;
        _wakeOnFootAt = null;
        var gameState = nogame.modules.tale.TaleNarrationBindings.TryGetGameState();
        if (gameState == null) return;
        _putWalkerAt(spot, gameState);
        Trace(_dc, $"The player wakes at rest point {_wakeId}, {spot}, with {gameState.Health} health.");
        nogame.characters.citizen.ConfrontEvents.Push(RestPoints.EventWoke, $"rest:{_wakeId}");
    }


    /** On foot, on the floor under <paramref name="spot"/> (as an NPC finds its floor). */
    private void _putWalkerAt(Vector3 spot, nogame.GameState gameState)
    {
        var ePlayer = _engine.Player.Value;
        if (!ePlayer.IsAlive) return;
        try
        {
            spot.Y = nogame.characters.citizen.PlayerApproach.FloorAt(spot, ePlayer);
        }
        catch (Exception e)
        {
            Trace(_dc, $"No floor under the rest point spot {spot} yet ({e.Message}); the saved height stands.");
        }
        I.Get<engine.joyce.TransformApi>().SetPosition(ePlayer, spot);
        gameState.PlayerPosition = (engine.geom.SerializableVector3)spot;
    }


    private void _removeOverlay()
    {
        if (_eOverlay.IsAlive) _eOverlay.Dispose();
        if (_eCause.IsAlive) _eCause.Dispose();
        _eOverlay = default;
        _eCause = default;
    }


    protected override void OnModuleActivate()
    {
        IsKnockedOut = false;
        lock (_loHit) _lastHit = null;
        _engine.OnLogicalFrame += _onLogicalFrame;
        _wakeOnFootAt = null;
        I.Get<engine.news.SubscriptionManager>().Subscribe(
            nogame.modules.playerhover.MainPlayModule.EventTypeIsPersonActivated, _onPersonActivated);
    }


    protected override void OnModuleDeactivate()
    {
        _engine.OnLogicalFrame -= _onLogicalFrame;
        I.Get<engine.news.SubscriptionManager>().Unsubscribe(
            nogame.modules.playerhover.MainPlayModule.EventTypeIsPersonActivated, _onPersonActivated);
        _removeOverlay();
        IsKnockedOut = false;
    }
}
