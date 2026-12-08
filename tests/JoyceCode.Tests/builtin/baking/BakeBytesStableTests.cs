using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using builtin.baking;
using engine.joyce;
using Xunit;

namespace JoyceCode.Tests.builtin.baking;

/**
 * KAR-502: a bake's bytes depend on its content only. Two bakes of the same content used to
 * differ (9 of 27 files, measured 2026-11-25): MessagePack's Lz4BlockArray compresses each
 * segment of its pooled output buffer as its own block, and the segment sizes came from the
 * process-wide ArrayPool - 32 KiB blocks in one Chushi run, 64 KiB in another. File size or
 * hash then said nothing about whether two bakes agree.
 */
public class BakeBytesStableTests
{
    private static ModelAnimationCollection _animations(int nMatrices)
    {
        var rnd = new Random(502);
        var matrices = new Matrix4x4[nMatrices];
        for (int i = 0; i < nMatrices; i++)
        {
            // Compressible but not trivially so, like baked bone matrices.
            float f = (float)rnd.NextDouble();
            matrices[i] = Matrix4x4.CreateRotationY(f) * Matrix4x4.CreateTranslation(f, 2f * f, 0.5f);
        }
        return new ModelAnimationCollection
        {
            MapAnimations = new SortedDictionary<string, ModelAnimation>(),
            AllBakedMatrices = matrices
        };
    }


    private static byte[] _write(ModelAnimationCollection mac)
    {
        using var ms = new MemoryStream();
        ModelAnimationCollectionWriter.Write(ms, mac);
        return ms.ToArray();
    }


    [Fact]
    public void AnAnimationBakeIsByteIdentical_AloneOrBesideOthers()
    {
        // ~3.8 MB uncompressed like a real ac- file: more 32 KiB segments than the pool's
        // bucket holds (100), so concurrent bakes drain it and get 64 KiB arrays instead.
        var mac = _animations(60_000);
        byte[] alone = _write(mac);

        var together = Enumerable.Range(0, 6).Select(_ => Task.Run(() => _write(mac))).ToArray();
        Task.WaitAll(together);

        foreach (var t in together)
        {
            Assert.Equal(alone.Length, t.Result.Length);
            Assert.True(alone.SequenceEqual(t.Result), "a bake written beside others differs in its bytes from one written alone");
        }
        Assert.True(alone.SequenceEqual(_write(mac)), "a later bake differs in its bytes");
    }


    [Fact]
    public void AStableBakeStillReads()
    {
        var mac = _animations(5_000);
        var read = ModelAnimationCollectionReader.Read(new MemoryStream(_write(mac)));
        Assert.NotNull(read);
        Assert.Equal(mac.AllBakedMatrices, read!.AllBakedMatrices);
    }
}
