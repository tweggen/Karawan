using engine;
using engine.news;
using static engine.Logger;

namespace nogame.modules.fight;


/**
 * KAR-593 (docs/tale/plans/proposed/TALE-FIGHT-STRATEGIES.md §9.3, owner D9): drinking a flask, and
 * the flask maximum the collected cubes earn. The rules are Flasks'.
 *
 *   - WalkController calls TryDrink on the drink action (on foot only); while IsDrinking it stands
 *     the player still and throws no punch - until there is a drink clip.
 *   - Every logical frame the drink's healing goes into GameState.Health, never above 1000.
 *   - KnockoutModule.NoteHit - every source of damage - interrupts it (NoteHit, any thread).
 *   - Collecting cubes (CollectCubes) raises GameState.FlaskMax; RestBehavior refills the charges.
 */
public class FlaskModule : AModule
{
    private static readonly engine.Dc _dc = engine.Dc.TaleEntity;

    /** The running module; null when none runs. */
    public static FlaskModule Current { get; private set; }

    private readonly FlaskDrink _drink = new();
    private volatile bool _hitNoted;

    public bool IsDrinking => _drink.IsDrinking;


    /** A hit landed on the player (any thread): a drink in progress stops at the next frame. */
    public static void NoteHit()
    {
        if (Current is { } m) m._hitNoted = true;
    }


    /**
     * The drink action (logical thread): start a drink, or say why not (EventDrinkRefused).
     * <paramref name="striking"/>: the player's punch is still running.
     */
    public bool TryDrink(bool striking)
    {
        var gameState = nogame.modules.tale.TaleNarrationBindings.TryGetGameState();
        if (gameState == null) return false;
        var why = Flasks.MayDrink(gameState.FlaskCharges, gameState.Health, RestPoints.RestHealth,
            striking, _drink.IsDrinking, KnockoutModule.IsKnockedOut);
        if (why != Flasks.Refusal.None)
        {
            Trace(_dc, $"FlaskModule: drink refused ({Flasks.NameOf(why)}), charges {gameState.FlaskCharges}/{gameState.FlaskMax}, health {gameState.Health}.");
            I.Get<EventQueue>().Push(new Event(Flasks.EventDrinkRefused, Flasks.NameOf(why)));
            return false;
        }
        gameState.FlaskCharges--;
        _hitNoted = false;
        _drink.Start();
        Trace(_dc, $"FlaskModule: drinking, charges left {gameState.FlaskCharges}/{gameState.FlaskMax}, health {gameState.Health}.");
        return true;
    }


    /**
     * <paramref name="count"/> cubes collected (logical thread): count them, and raise the flask
     * maximum when they earn one (it arrives empty - flasks refill only at a rest).
     */
    public static void CollectCubes(nogame.GameState gameState, int count = 1)
    {
        if (gameState == null || count <= 0) return;
        gameState.NumberCubes += count;
        int before = gameState.FlaskMax;
        gameState.FlaskMax = Flasks.RaisedMax(before, gameState.NumberCubes);
        if (gameState.FlaskMax <= before) return;
        Trace(_dc, $"FlaskModule: {gameState.NumberCubes} cubes earn flask {gameState.FlaskMax}.");
        KnockoutModule.Flash("A new flask");
        try
        {
            I.Get<EventQueue>().Push(new Event(Flasks.EventFlaskAdded, $"{gameState.FlaskCharges}/{gameState.FlaskMax}"));
        }
        catch (System.Exception) { /* no engine (tests) */ }
    }


    private void _onLogicalFrame(object sender, float dt)
    {
        if (!_drink.IsDrinking) return;
        var gameState = nogame.modules.tale.TaleNarrationBindings.TryGetGameState();
        if (gameState == null) return;

        if (_hitNoted || KnockoutModule.IsKnockedOut)
        {
            _hitNoted = false;
            _drink.Interrupt();
            Trace(_dc, $"FlaskModule: a hit interrupts the drink after {_drink.Healed} health.");
            I.Get<EventQueue>().Push(new Event(Flasks.EventDrinkInterrupted, _drink.Healed.ToString()));
            return;
        }

        int heal = _drink.Tick(dt, out bool finished);
        if (heal > 0) gameState.Health = System.Math.Min(RestPoints.RestHealth, gameState.Health + heal);
        if (finished)
        {
            Trace(_dc, $"FlaskModule: the drink gave {_drink.Healed}, health {gameState.Health}.");
            I.Get<EventQueue>().Push(new Event(Flasks.EventDrank, _drink.Healed.ToString()));
        }
    }


    protected override void OnModuleDeactivate()
    {
        _engine.OnLogicalFrame -= _onLogicalFrame;
        _drink.Interrupt();
        if (Current == this) Current = null;
    }


    protected override void OnModuleActivate()
    {
        Current = this;
        _hitNoted = false;
        _engine.OnLogicalFrame += _onLogicalFrame;
    }
}
