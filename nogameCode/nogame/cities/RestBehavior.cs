using System.Numerics;
using engine;
using engine.news;
using nogame.modules.fight;
using nogame.tools;
using static engine.Logger;

namespace nogame.cities;


/**
 * KAR-591 (docs/tale/plans/proposed/TALE-FIGHT-STRATEGIES.md §9.2, owner D8): a polytope is a rest
 * point the player uses on purpose. Within RestPoints.Reach of its ball, on foot, "E to rest" shows,
 * as "E to Talk" does for an NPC. Resting heals to 1000, counts in NumberPolytopes, refills the
 * flasks (KAR-593), and makes this polytope the last rest point, where a knockout wakes the player
 * (KnockoutModule).
 *
 * A rest never touches TALE: no NPC, grudge, racket or standing is reset. The ball is not consumed.
 */
public class RestBehavior : ANearbyBehavior
{
    private static readonly engine.Dc _dc = engine.Dc.TaleEntity;

    public required string Cluster { get; init; }
    public required string Fragment { get; init; }
    /** The ball's world position. */
    public required Vector3 Stand { get; init; }

    public override string Prompt => "E to rest";
    public override string Name => "nogame.polytope.rest";
    public override float Distance { get; set; } = RestPoints.Reach;

    /** On foot only: the ship does not rest. */
    protected override bool IsAvailable =>
        nogame.modules.tale.TaleNarrationBindings.TryGetGameState() is { PlayerEntity: 1 };


    protected override void OnAction(Event ev)
    {
        ev.IsHandled = true;
        var gameState = nogame.modules.tale.TaleNarrationBindings.TryGetGameState();
        if (gameState == null || gameState.PlayerEntity != 1) return;
        if (KnockoutModule.IsKnockedOut) return;

        Vector3 spot = gameState.PlayerPosition;
        gameState.LastRestPoint = RestPoints.Record(Cluster, Fragment, Stand, spot);
        gameState.Health = RestPoints.RestHealth;
        gameState.NumberPolytopes++;
        gameState.FlaskCharges = gameState.FlaskMax;   // KAR-593: flasks refill only here
        string id = RestPoints.IdOf(Cluster, Fragment);
        Trace(_dc, $"The player rests at {id} (ball {Stand}, standing at {spot}).");
        KnockoutModule.Flash("Rested");
        try
        {
            var sound = I.Get<Boom.ISoundAPI>().FindSound("polyball.ogg");
            sound.Volume = 0.03f;
            sound.Play();
        }
        catch (System.Exception) { /* no sound (headless) */ }
        I.Get<EventQueue>().Push(new Event(RestPoints.EventRested, id));
    }
}
