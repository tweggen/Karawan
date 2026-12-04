using System.Numerics;
using System.Threading.Tasks;

namespace Boom;


/**
 * A sound that plays nothing (KAR-530): what the headless game hands out. Every property can be
 * set and read back; Play and Stop do nothing. Never null, because callers set properties on the
 * sound they are given (PlingPlayer, DriveCarCollisionsController).
 */
public sealed class NullSound : ISound
{
    public Vector3 Position { get; set; }
    public Vector3 Velocity { get; set; }
    public bool IsLooped { get; set; }
    public float Volume { get; set; } = 1f;
    public float Speed { get; set; } = 1f;
    public uint SoundMask { get; set; } = 0xffffffff;
    public void Play() { }
    public void Stop() { }
    public void Dispose() { }
}


/**
 * The sound API of the headless game (KAR-530): loads nothing, plays nothing, and touches no
 * audio library - OpenAL's natives are only loaded by Boom.OpenAL's first call, which this never
 * makes.
 */
public sealed class NullSoundAPI : ISoundAPI
{
    public uint SoundMask { get; set; } = 0xffffffff;
    public void SetupDone() { }
    public Task<ISound> LoadSound(string uri) => Task.FromResult<ISound>(new NullSound());
    public ISound FindSound(string uri) => new NullSound();
    public void Dispose() { }
}
