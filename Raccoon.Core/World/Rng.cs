namespace Raccoon.World;

/// <summary>
/// Small, stable random number generator for level generation (PCG32, XSH-RR variant).
/// <para>
/// Use this instead of <see cref="System.Random"/> for anything that must give the same result from the same seed:
/// System.Random's seeded sequence is not guaranteed to stay the same across .NET versions, this one is fixed by its code
/// (and pinned by a unit test). See docs/LEVEL_GENERATION.md, "Determinism rules".
/// </para>
/// <para>
/// Each generation step works on its own <see cref="Fork"/> of the level's root generator, so adding a roll to one step
/// never shifts the numbers another step sees.
/// </para>
/// </summary>
public sealed class Rng
{
    private const ulong Multiplier = 6364136223846793005UL;
    private ulong _state;
    private readonly ulong _increment;

    public ulong Seed { get; }

    public Rng(ulong seed, ulong stream = 0x9E3779B97F4A7C15UL)
    {
        Seed = seed;
        _increment = (stream << 1) | 1UL;
        _state = 0;
        NextUInt();
        _state += seed;
        NextUInt();
    }

    /// <summary>An independent generator for one named step, derived only from this generator's seed and the name.</summary>
    public Rng Fork(string name) => new(StableHash.Of(Seed, name), StableHash.Of(name));

    /// <summary>An independent generator for one numbered item of a step (house 3, lot 7, ...).</summary>
    public Rng Fork(string name, int index) => new(StableHash.Of(Seed, name, index), StableHash.Of(name));

    public uint NextUInt()
    {
        ulong old = _state;
        _state = unchecked(old * Multiplier + _increment);
        uint xorShifted = (uint)(((old >> 18) ^ old) >> 27);
        int rot = (int)(old >> 59);
        return (xorShifted >> rot) | (xorShifted << ((-rot) & 31));
    }

    /// <summary>Integer in [min, maxExclusive). Unbiased (rejection sampling).</summary>
    public int Range(int min, int maxExclusive)
    {
        if (maxExclusive <= min) return min;
        uint span = (uint)(maxExclusive - min);
        uint limit = uint.MaxValue - uint.MaxValue % span;
        uint r;
        do r = NextUInt(); while (r >= limit);
        return min + (int)(r % span);
    }

    /// <summary>Integer in [min, max], both inclusive.</summary>
    public int Between(int min, int max) => Range(min, max + 1);

    /// <summary>Float in [0, 1). Only for rolls; generation itself stays on integer tiles.</summary>
    public float NextFloat() => (NextUInt() >> 8) * (1f / (1 << 24));

    public bool Chance(float probability) => NextFloat() < probability;

    public T Pick<T>(IReadOnlyList<T> items) => items[Range(0, items.Count)];

    /// <summary>Index picked with the given relative weights.</summary>
    public int PickWeighted(IReadOnlyList<float> weights)
    {
        float total = 0f;
        foreach (float w in weights) total += w;
        float r = NextFloat() * total;
        for (int i = 0; i < weights.Count; i++)
        {
            r -= weights[i];
            if (r < 0f) return i;
        }
        return weights.Count - 1;
    }

    public void Shuffle<T>(IList<T> items)
    {
        for (int i = items.Count - 1; i > 0; i--)
        {
            int j = Range(0, i + 1);
            (items[i], items[j]) = (items[j], items[i]);
        }
    }
}

/// <summary>
/// Stable 64-bit hashing (FNV-1a) for seeds. Never use <see cref="string.GetHashCode()"/> for this:
/// .NET randomizes string hashes per process.
/// </summary>
public static class StableHash
{
    private const ulong Offset = 14695981039346656037UL, Prime = 1099511628211UL;

    public static ulong Of(string text) => Add(Offset, text);
    public static ulong Of(ulong seed, string text) => Add(Add(Offset, seed), text);
    public static ulong Of(ulong seed, string text, long index) => Add(Add(Add(Offset, seed), text), index);

    public static ulong Add(ulong hash, string text)
    {
        foreach (char c in text)
        {
            hash = unchecked((hash ^ (byte)c) * Prime);
            hash = unchecked((hash ^ (byte)(c >> 8)) * Prime);
        }
        // Terminator, so ("ab", "c") and ("a", "bc") differ.
        return unchecked((hash ^ 0xFF) * Prime);
    }

    public static ulong Add(ulong hash, long value)
    {
        ulong v = unchecked((ulong)value);
        for (int i = 0; i < 8; i++)
        {
            hash = unchecked((hash ^ (byte)(v >> (i * 8))) * Prime);
        }
        return hash;
    }

    public static ulong Add(ulong hash, ulong value) => Add(hash, unchecked((long)value));

    public static ulong Add(ulong hash, ReadOnlySpan<byte> bytes)
    {
        foreach (byte b in bytes) hash = unchecked((hash ^ b) * Prime);
        return hash;
    }
}
