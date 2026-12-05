using System.Numerics;
using engine.physics.systems;
using Xunit;

namespace JoyceCode.Tests.engine.physics;


/**
 * KAR-536: a kinematic body follows its transform with the velocity of the last step - and a
 * placement is not a step. A walker put 150 m away in one frame got 150 m / (1/60 s) = 9000 m/s;
 * standing still afterwards, its body kept that velocity (MoveKineticsSystem reset it only on the
 * next move), and the player's viewer raced across the world. Measured headless: the logical queue
 * 9999 actions before, ~300 after; the lift script 5 of 5 green, before it failed every time the
 * passenger stood north of the start.
 */
public class KinematicVelocityTests
{
    private const float Dt = 1f / 60f;

    [Fact]
    public void AStepMovesWithItsVelocity()
    {
        var v = MoveKineticsSystem.KinematicVelocity(new Vector3(10, 0, 0), new Vector3(10.025f, 0, 0), Dt);
        Assert.Equal(1.5f, v.X, 3);   // walking: 1.5 m/s
    }


    [Fact]
    public void AFastCarIsStillAMotion()
    {
        var v = MoveKineticsSystem.KinematicVelocity(Vector3.Zero, new Vector3(0, 0, 70f * Dt), Dt);
        Assert.Equal(70f, v.Z, 2);
    }


    [Fact]
    public void APlacementIsNotAVelocity()
    {
        // The teleport that sent the player's viewer across the world: 150 m in one frame.
        Assert.Equal(Vector3.Zero, MoveKineticsSystem.KinematicVelocity(
            new Vector3(-337, 40, -336), new Vector3(-317, 40, -187), Dt));
        Assert.Equal(Vector3.Zero, MoveKineticsSystem.KinematicVelocity(Vector3.One, Vector3.One * 2f, 0f));
    }
}
