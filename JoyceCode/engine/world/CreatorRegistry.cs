using System;
using System.Collections.Generic;
using static engine.Logger;

namespace engine.world;


/**
 * The creators that rebuild saved entities, by the id a saved Creator component carries.
 *
 * KAR-537: a creator's id is derived from its type's full name (StableIdOf), not handed out in
 * registration order. It used to be: the taxi, fishmonger and request creators were 512, 513 and
 * 514 in the session that saved, and in the session that loaded only the taxi's existed when
 * loading began - the saved 514 resolved to nothing and the game died. A stable id also survives
 * creators being added or registered in another order.
 */
public class CreatorRegistry : AModule
{
    private GenericIdRegistry<ICreator> _reg =
        new(engine.world.components.Creator.CreatorId_HardcodeMax + 1);


    /** The id a creator of this type always gets: FNV-1a of its full name, above the hardcoded range. */
    public static ushort StableIdOf(Type creatorType) => StableIdOf(creatorType.FullName ?? creatorType.Name);


    /** <see cref="StableIdOf(Type)"/> by the type's full name (namespace.Name). */
    public static ushort StableIdOf(string fullName)
    {
        uint hash = 2166136261u;
        foreach (char c in fullName)
        {
            hash ^= c;
            hash *= 16777619u;
        }
        const uint first = engine.world.components.Creator.CreatorId_HardcodeMax + 1;
        return (ushort)(first + hash % (ushort.MaxValue + 1u - first));
    }


    public ushort FindCreatorId(ICreator iCreator) => (ushort) _reg.FindId(iCreator);


    /** Null for an id nothing is registered under - a save from another build, say: logged, not thrown. */
    public ICreator GetCreator(ushort creatorId)
    {
        if (_reg.TryGet(creatorId, out var iCreator)) return iCreator;
        Error($"No creator registered under id {creatorId}; the entity is loaded without it.");
        return null;
    }


    public void UnregisterCreator(ICreator iCreator) => _reg.Unregister(iCreator);

    public void RegisterCreator(ICreator iCreator) => _reg.Register(iCreator, StableIdOf(iCreator.GetType()));


    /**
     * KAR-537: the one creator of type <typeparamref name="T"/>, registered on first use. GameSetup
     * asks for every saved quest's creator before a game is loaded; the modules that create
     * those quests ask again and get the same instance.
     */
    public T Ensure<T>() where T : class, ICreator, new()
    {
        lock (_ensureLo)
        {
            if (_reg.TryGet(StableIdOf(typeof(T)), out var existing) && existing is T t) return t;
            var created = new T();
            RegisterCreator(created);
            return created;
        }
    }

    private readonly object _ensureLo = new();
}
