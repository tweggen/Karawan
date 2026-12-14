using nogame.modules.playerhover;
using Xunit;

namespace JoyceCode.Tests.nogame;

/**
 * KAR-576: a moving car hitting the walking player costs health; walking into a standing car
 * costs nothing (owner, 2026-12-14).
 */
public class CarHitsWalkerTests
{
    [Theory]
    [InlineData(0f)]      // waiting at a junction, or wrecked in the street
    [InlineData(0.5f)]
    [InlineData(1.99f)]
    public void AStandingOrCreepingCar_IsWalkedInto_Free(float speed)
    {
        Assert.Equal(0, CarHitsWalker.DamageAt(speed));
    }


    [Theory]
    [InlineData(CarHitsWalker.MinSpeed)]
    [InlineData(8f)]      // town traffic
    [InlineData(25f)]
    public void AMovingCar_Hits_AtTheShipsCarPrice(float speed)
    {
        Assert.Equal(CarHitsWalker.Damage, CarHitsWalker.DamageAt(speed));
        Assert.Equal(17, CarHitsWalker.Damage);
    }
}
