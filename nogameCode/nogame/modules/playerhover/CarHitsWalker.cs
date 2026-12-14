namespace nogame.modules.playerhover;


/**
 * KAR-576: a car hitting the walking player costs health (owner, 2026-12-14). Only a moving car
 * hits: walking into a car that waits at a junction, or one wrecked and lying in the street, is the
 * player bumping into it and costs nothing (KAR-575: on foot no contact costs anything else).
 *
 * Pure, so the rule is testable without the game. The speed is the car's own, from its body: a
 * traffic car is kinematic and its velocity follows its motion, zero when it stands.
 */
public static class CarHitsWalker
{
    /** Below this speed (m/s, about 7 km/h) a car does not hit, it is walked into. */
    public const float MinSpeed = 2f;

    /** What a hit costs - the ship's price for a car (DriveCarCollisionsController). */
    public const int Damage = 17;

    /** The health a contact with a car moving at <paramref name="carSpeed"/> costs the walker. */
    public static int DamageAt(float carSpeed) => carSpeed >= MinSpeed ? Damage : 0;
}
