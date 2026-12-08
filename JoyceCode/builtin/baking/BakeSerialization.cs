using System.Buffers;
using MessagePack;

namespace builtin.baking;

/**
 * KAR-502: the MessagePack options every baked file is written with - the same bytes for the
 * same content, whatever else the process is doing.
 *
 * Lz4BlockArray compresses each segment of the serializer's output buffer as its own block, and
 * a segment is as long as the array the buffer pool hands out. The default pool
 * (SequencePool.Shared) is process-wide, and its ArrayPool keeps at most 100 arrays per size:
 * an animation bake (~3.8 MB, ~120 segments of 32 KiB) beside other bakes - Chushi runs one task
 * per model - drains the 32 KiB bucket and continues with 64 KiB arrays. Measured: two bakes of
 * identical content, 32 KiB blocks in one and 64 KiB in the other, 9 of 27 files of different
 * size.
 *
 * So each write gets a pool of its own, fresh and private, with room for every segment of the
 * largest bake: its segment sizes then depend on the content alone. The file format is
 * unchanged; readers keep the shared pool.
 */
public static class BakeSerialization
{
    /** Arrays per size in a write's own pool: more 32 KiB segments than any bake needs (~120). */
    private const int ArraysPerBucket = 4096;

    /** Fresh options for ONE write - never share them between writes or threads. */
    public static MessagePackSerializerOptions ForOneWrite() =>
        MessagePackSerializerOptions.Standard
            .WithCompression(MessagePackCompression.Lz4BlockArray)
            .WithPool(new SequencePool(4, ArrayPool<byte>.Create(81920, ArraysPerBucket)));
}
