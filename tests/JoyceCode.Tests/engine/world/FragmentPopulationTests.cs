using engine.world;
using Xunit;

namespace JoyceCode.Tests.engine.world;

/// <summary>
/// KAR-598: a fragment counts as populated for a kind while it is requested as that kind, not
/// merely because it was loaded as that kind once. A fragment the fullscreen map still requests in
/// 2D kept counting as 3D-populated: traffic and NPCs spawned there, and its city never depopulated.
/// The 3D population holds for a grace period after the last 3D request.
/// </summary>
public class FragmentPopulationTests
{
    private static readonly byte Both = (byte)(FragmentVisibility.Visible3dNow | FragmentVisibility.Visible2dNow);
    private static readonly byte Only2d = FragmentVisibility.Visible2dNow;
    private static readonly byte Only3d = FragmentVisibility.Visible3dNow;


    [Fact]
    public void AFragmentLoadedIn3d_ThatOnlyTheMapStillRequests_IsNotPopulatedIn3d_OnceTheGraceIsOver()
    {
        byte how = FragmentPopulation.PopulatedHow(loadedHow: Both, requestedHow: Only2d, requested3dRecently: false);

        Assert.Equal(0, how & FragmentVisibility.Visible3dNow);
        Assert.Equal(Only2d, how);
    }


    [Fact]
    public void AGapInThe3dRequest_WithinTheGrace_KeepsItPopulatedIn3d()
    {
        // While the player gets into the ship, the walker's viewer hands over to the ship's: for a
        // loader round only the minimap requests the player's surroundings. tale-confront and
        // tale-racket lost the fight the player was getting away from when this depopulated.
        Assert.Equal(Both, FragmentPopulation.PopulatedHow(Both, Only2d, requested3dRecently: true));
        Assert.Equal(Only3d, FragmentPopulation.PopulatedHow(Only3d, 0, requested3dRecently: true));
    }


    [Fact]
    public void AFragmentRequestedIn3d_IsPopulatedIn3d_OnlyOnceItIsLoadedSo()
    {
        Assert.Equal(Only3d, FragmentPopulation.PopulatedHow(Only3d, Both, requested3dRecently: true));
        Assert.Equal(0, FragmentPopulation.PopulatedHow(0, Only3d, requested3dRecently: true));
    }


    [Fact]
    public void NoRequestAtAll_AfterTheGrace_IsNotPopulated()
    {
        Assert.Equal(0, FragmentPopulation.PopulatedHow(Both, 0, requested3dRecently: false));
    }


    [Fact]
    public void Losing3d_IsSignalled_OnlyOnTheTransition()
    {
        Assert.True(FragmentPopulation.Lost3d(before: Both, after: Only2d));
        Assert.False(FragmentPopulation.Lost3d(before: Only2d, after: Only2d));
        Assert.False(FragmentPopulation.Lost3d(before: Only2d, after: Both));
        Assert.False(FragmentPopulation.Lost3d(before: Both, after: Both));
        // Losing only the map's 2D request is not a depopulation.
        Assert.False(FragmentPopulation.Lost3d(before: Both, after: Only3d));
    }
}
