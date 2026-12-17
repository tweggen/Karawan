using engine.tale;
using Xunit;

namespace JoyceCode.Tests.engine.tale;

/**
 * KAR-570: the knockout screen says what knocked the player out.
 */
public class KnockoutCauseTests
{
    [Fact]
    public void APunch_NamesTheRoleAndTheGroup()
    {
        var hit = new KnockoutCause.Hit(KnockoutCause.Kind.Punch, 4097, "drifter", "Rusted Syndicate");
        Assert.Equal("Last hit: a punch from a drifter of Rusted Syndicate.", KnockoutCause.Describe(hit));
        Assert.EndsWith("(NPC 4097)", KnockoutCause.ForLog(hit));
    }


    [Fact]
    public void APunch_WithoutAGroup_OrARole_StillSaysAPunch()
    {
        Assert.Equal("Last hit: a punch from an authority.",
            KnockoutCause.Describe(new KnockoutCause.Hit(KnockoutCause.Kind.Punch, 1, "authority")));
        Assert.Equal("Last hit: a punch from someone.",
            KnockoutCause.Describe(new KnockoutCause.Hit(KnockoutCause.Kind.Punch, 1)));
    }


    [Fact]
    public void ACarHittingTheWalker_SaysSo_NotTheShip()
    {
        Assert.Equal("Last hit: a car hit you.",
            KnockoutCause.Describe(new KnockoutCause.Hit(KnockoutCause.Kind.CarHitWalker)));
    }


    [Fact]
    public void TheLog_CarriesTheDetail_TheScreenDoesNot()
    {
        // KAR-596: a script that lost health says which body took it.
        var hit = new KnockoutCause.Hit(KnockoutCause.Kind.CarHitWalker, Detail: "car3 at 8.3 m/s");
        Assert.Equal("Last hit: a car hit you.", KnockoutCause.Describe(hit));
        Assert.Equal("Last hit: a car hit you. [car3 at 8.3 m/s]", KnockoutCause.ForLog(hit));
        Assert.Equal("Last hit: a car hit you.", KnockoutCause.ForLog(new KnockoutCause.Hit(KnockoutCause.Kind.CarHitWalker)));
    }


    [Theory]
    [InlineData(KnockoutCause.Kind.ShipCar, "car")]
    [InlineData(KnockoutCause.Kind.ShipPedestrian, "pedestrian")]
    [InlineData(KnockoutCause.Kind.ShipWall, "wall")]
    public void TheShipsContacts_SayWhatTheShipHit(KnockoutCause.Kind kind, string word)
    {
        string text = KnockoutCause.Describe(new KnockoutCause.Hit(kind));
        Assert.StartsWith("Last hit: your ship", text);
        Assert.Contains(word, text);
    }


    [Fact]
    public void NoHitNoted_MeansTheHealthWasAlreadyGone()
    {
        Assert.Equal("Your health had already run out.", KnockoutCause.Describe(null));
        Assert.Equal("Your health had already run out.", KnockoutCause.Describe(new KnockoutCause.Hit(KnockoutCause.Kind.None)));
    }
}
