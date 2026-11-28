using System.Collections.Generic;
using System.Linq;
using engine.news;
using Xunit;

namespace JoyceCode.Tests.engine.news;

/**
 * KAR-509: pressing interact crashed in the subscriber sort - an NPC with a NaN world position
 * gave a NaN distance, and Single.Sign(NaN) throws. A non-finite distance now counts as
 * infinitely far, in a consistent order.
 */
public class SubscriptionDistancesTests
{
    [Fact]
    public void NonFiniteDistances_CountAsFarthest_AndNeverThrow()
    {
        Assert.True(SubscriptionDistances.Compare(float.NaN, 25000f) > 0);
        Assert.True(SubscriptionDistances.Compare(25000f, float.NaN) < 0);
        Assert.Equal(0, SubscriptionDistances.Compare(float.NaN, float.NaN));
        Assert.Equal(0, SubscriptionDistances.Compare(float.PositiveInfinity, float.MaxValue));
        Assert.True(SubscriptionDistances.Compare(1f, 2f) < 0);
        Assert.Equal(0, SubscriptionDistances.Compare(3f, 3f));
    }


    [Fact]
    public void ASortWithNaNDistances_KeepsTheNearestFirst()
    {
        var distances = new List<float> { float.NaN, 24993.9f, 4f, float.NaN, float.NegativeInfinity, 900f };
        for (int i = 0; i < 50; i++) distances.Add(i % 3 == 0 ? float.NaN : i * 10f);

        distances.Sort(SubscriptionDistances.Compare);

        Assert.Equal(4f, distances[0]);
        var finite = distances.TakeWhile(float.IsFinite).ToList();
        Assert.Equal(finite.OrderBy(x => x), finite);
        Assert.All(distances.Skip(finite.Count), d => Assert.False(float.IsFinite(d)));
    }
}
