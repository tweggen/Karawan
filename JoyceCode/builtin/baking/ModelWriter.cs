using System.IO;
using engine.joyce;
using MessagePack;

namespace builtin.baking;

/**
 * Writes a baked mo-{hash} model. Mirrors ModelAnimationCollectionWriter,
 * including the compression, so both bake artifacts share one format decision.
 */
public class ModelWriter
{
    public static void Write(Stream stream, Model model)
    {
        // KAR-502: a pool of its own, so the bytes depend on the content alone.
        MessagePackSerializerOptions options = BakeSerialization.ForOneWrite();
        MessagePackSerializer.Serialize(stream, model, options);
    }
}
