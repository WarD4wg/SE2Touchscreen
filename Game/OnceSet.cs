using System.Collections.Concurrent;

namespace SE2Touchscreen.Game;

/// <summary>
/// A "log this only once" key set, safe from any thread (the server tick, the client aim jobs and the render job all
/// log through these). Add returns true the first time a key is seen. It forgets everything past MaxKeys, so a key
/// built from changing text can never grow it without end.
/// </summary>
internal sealed class OnceSet
{
    private const int MaxKeys = 2000;
    private readonly ConcurrentDictionary<string, byte> _seen = new();

    private int _count;   // kept by hand: ConcurrentDictionary.Count takes every lock, and Add runs every frame

    public bool Add(string key)
    {
        if (!_seen.TryAdd(key, 0)) return false;   // the usual case: seen already, nothing locked but one bucket
        if (System.Threading.Interlocked.Increment(ref _count) > MaxKeys) Clear();
        return true;
    }

    public void Clear() { _seen.Clear(); System.Threading.Interlocked.Exchange(ref _count, 0); }
}
