using System.IO;
using engine.joyce;
using MessagePack;
using MessagePack.Resolvers;

namespace builtin.baking;

public class ModelAnimationCollectionWriter
{
    public static void Write(Stream stream, ModelAnimationCollection modelAnimationCollection)
    {
        // KAR-502: a pool of its own, so the bytes depend on the content alone.
        MessagePackSerializerOptions options = BakeSerialization.ForOneWrite();
        MessagePackSerializer.Serialize(stream, modelAnimationCollection, options);
    }  
}