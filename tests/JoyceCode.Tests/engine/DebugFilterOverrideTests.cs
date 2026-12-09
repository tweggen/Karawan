using engine;
using Xunit;

namespace JoyceCode.Tests.engine;


/**
 * KAR-559: JOYCE_DEBUG_CATEGORIES turns categories on (or off with '-') for one run, so the
 * headless game scripts in CI log the TALE traces that explain a failure. DebugFilter is process
 * state: the tests run alone (collection "logtarget") and restore what they changed.
 */
[Collection("logtarget")]
public class DebugFilterOverrideTests
{
    [Fact]
    public void NamesTurnCategoriesOnAndOffIgnoringCaseAndUnknownNames()
    {
        bool metrics = DebugFilter.Is(Dc.TaleMetrics), social = DebugFilter.Is(Dc.TaleSocial);
        try
        {
            DebugFilter.SetCategory(Dc.TaleMetrics, false);
            DebugFilter.SetCategory(Dc.TaleSocial, true);

            int applied = DebugFilter.ApplyOverrides(" TaleMetrics , -talesocial, nosuchcategory, _Count");

            Assert.Equal(2, applied);
            Assert.True(DebugFilter.Is(Dc.TaleMetrics));
            Assert.False(DebugFilter.Is(Dc.TaleSocial));
        }
        finally
        {
            DebugFilter.SetCategory(Dc.TaleMetrics, metrics);
            DebugFilter.SetCategory(Dc.TaleSocial, social);
        }
    }


    [Fact]
    public void NothingSetChangesNothing()
    {
        Assert.Equal(0, DebugFilter.ApplyOverrides(null));
        Assert.Equal(0, DebugFilter.ApplyOverrides("  "));
    }
}
