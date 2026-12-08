using System.Collections.Generic;
using System.IO;
using System.Numerics;
using builtin.baking;
using engine.joyce;
using MessagePack;
using Xunit;

namespace JoyceCode.Tests.builtin.baking;

/** KAR-502: BakeComparer judges two bakes by content, never by their bytes. */
public class BakeComparerTests
{
    private static ModelAnimationCollection _animations(float shift = 0f)
    {
        var m = new Matrix4x4[3000];
        for (int i = 0; i < m.Length; i++) m[i] = Matrix4x4.CreateRotationY(i * 0.001f) * Matrix4x4.CreateTranslation(i, shift, 0f);
        return new ModelAnimationCollection { MapAnimations = new SortedDictionary<string, ModelAnimation>(), AllBakedMatrices = m };
    }

    private static byte[] _bake(ModelAnimationCollection mac)
    {
        using var ms = new MemoryStream();
        ModelAnimationCollectionWriter.Write(ms, mac);
        return ms.ToArray();
    }

    /** The same content, compressed in one block instead of many: other bytes. */
    private static byte[] _bakeInOneBlock(ModelAnimationCollection mac) =>
        MessagePackSerializer.Serialize(mac, MessagePackSerializerOptions.Standard.WithCompression(MessagePackCompression.Lz4Block));


    [Fact]
    public void TheSameContentInOtherBytesIsTheSame()
    {
        var a = _bake(_animations());
        var b = _bakeInOneBlock(_animations());
        Assert.NotEqual(a, b);
        Assert.Null(BakeComparer.FirstDifference(a, b));
    }


    [Fact]
    public void AChangedMatrixIsNamedByItsPath()
    {
        var mac = _animations();
        var changed = _animations();
        changed.AllBakedMatrices![1234].M42 += 0.5f;
        var d = BakeComparer.FirstDifference(_bake(mac), _bake(changed));
        Assert.NotNull(d);
        Assert.StartsWith("$[1][1234]", d);   // [Key(1)] AllBakedMatrices, element 1234
    }


    [Fact]
    public void ADifferenceBelowTheToleranceIsNone()
    {
        var a = _animations();
        var b = _animations();
        b.AllBakedMatrices![7].M41 += 1e-7f;
        Assert.Null(BakeComparer.FirstDifference(_bake(a), _bake(b)));
    }


    [Fact]
    public void TwoDirectoriesAreComparedFileByFile()
    {
        var root = Path.Combine(Path.GetTempPath(), "kar502-" + System.Guid.NewGuid().ToString("N"));
        string da = Path.Combine(root, "a"), db = Path.Combine(root, "b");
        Directory.CreateDirectory(da);
        Directory.CreateDirectory(db);
        try
        {
            File.WriteAllBytes(Path.Combine(da, "ac-same~"), _bake(_animations()));
            File.WriteAllBytes(Path.Combine(db, "ac-same~"), _bakeInOneBlock(_animations()));
            File.WriteAllBytes(Path.Combine(da, "ac-moved~"), _bake(_animations()));
            File.WriteAllBytes(Path.Combine(db, "ac-moved~"), _bake(_animations(shift: 1f)));
            File.WriteAllBytes(Path.Combine(da, "ac-lonely~"), _bake(_animations()));
            File.WriteAllText(Path.Combine(db, "not-a-bake.json"), "{}");

            var report = BakeComparer.Compare(da, db);
            Assert.Equal(2, report.Count);
            Assert.Contains(report, l => l.StartsWith("ac-lonely~: only in"));
            Assert.Contains(report, l => l.StartsWith("ac-moved~: $[1]"));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
