namespace engine.tale;


/**
 * KAR-570: what knocked the player out, said on the knockout screen. The owner was knocked out
 * three times in a row and could not tell by what: the screen was black and said nothing more.
 *
 * Every source of damage notes itself as the last hit (an NPC's punch on foot; the ship's contacts
 * with a car, a pedestrian, or a wall or the ground; a car hitting the walker, KAR-576); the
 * knockout screen reads the last one.
 * No hit noted at all means the health was already gone - from a save, or before the player got up.
 * Pure, so the text is testable without the game.
 */
public static class KnockoutCause
{
    public enum Kind { None, Punch, ShipCar, ShipPedestrian, ShipWall, CarHitWalker }

    /**
     * <paramref name="Detail"/> (KAR-596) is for the log only, never the screen: which body touched
     * which, and how - so a script that lost health says what took it.
     */
    public readonly record struct Hit(Kind Kind, int NpcId = -1, string Role = null, string Group = null,
        string Detail = null);


    /** The line under "You were knocked out." */
    public static string Describe(Hit? last)
    {
        if (last is not { } hit || hit.Kind == Kind.None) return "Your health had already run out.";
        return hit.Kind switch
        {
            Kind.Punch => $"Last hit: a punch from {_who(hit.Role, hit.Group)}.",
            Kind.ShipCar => "Last hit: your ship crashed into a car.",
            Kind.ShipPedestrian => "Last hit: your ship ran into a pedestrian.",
            Kind.ShipWall => "Last hit: your ship scraped a wall or the ground.",
            Kind.CarHitWalker => "Last hit: a car hit you.",
            _ => "Your health had already run out."
        };
    }


    /** For the log: the same, with the NPC's id and the hit's detail. */
    public static string ForLog(Hit? last)
    {
        string text = last is { Kind: Kind.Punch } punch ? $"{Describe(last)} (NPC {punch.NpcId})" : Describe(last);
        return last is { Detail: { Length: > 0 } detail } ? $"{text} [{detail}]" : text;
    }


    static string _who(string role, string group)
    {
        string r = string.IsNullOrWhiteSpace(role) ? "someone" : $"{_article(role)} {role}";
        return string.IsNullOrWhiteSpace(group) ? r : $"{r} of {group}";
    }


    static string _article(string word) =>
        "aeiouAEIOU".IndexOf(word[0]) >= 0 ? "an" : "a";
}
