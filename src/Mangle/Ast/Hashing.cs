using System.Buffers.Binary;
using System.Text;

namespace Mangle.Ast;

/// <summary>
/// Hash primitives that mirror the Go implementation. Keeping the exact same
/// values matters because hashes are used for ordering (and may reach
/// serialized data).
/// </summary>
public static class AstHash
{
    private const ulong FnvOffset64 = 14695981039346656037UL;
    private const ulong FnvPrime64 = 1099511628211UL;

    /// <summary>
    /// FNV-1, 64 bit. This is what Go's hash/fnv.New64 computes (note: not FNV-1a).
    /// </summary>
    public static ulong Fnv64(ReadOnlySpan<byte> data)
    {
        ulong h = FnvOffset64;
        foreach (byte b in data)
        {
            h *= FnvPrime64;
            h ^= b;
        }
        return h;
    }

    /// <summary>Hashes a string as UTF-8.</summary>
    public static ulong Fnv64(string s) => Fnv64(Encoding.UTF8.GetBytes(s));

    /// <summary>Scrambles all 64 bits of h, using the finalizer of splitmix64.</summary>
    public static ulong Mix(ulong h)
    {
        h ^= h >> 30;
        h *= 0xbf58476d1ce4e5b9UL;
        h ^= h >> 27;
        h *= 0x94d049bb133111ebUL;
        h ^= h >> 31;
        return h;
    }

    /// <summary>
    /// Combines two hashes so that order matters and no bits are lost.
    /// </summary>
    public static ulong Combine(ulong fst, ulong snd) => Mix(Mix(fst) ^ snd);

    /// <summary>Computes the hash of a term: a symbol plus base-term arguments.</summary>
    public static ulong TermHash(string symbol, IReadOnlyList<BaseTerm> args)
    {
        ulong h = Fnv64(symbol);
        Span<byte> buf = stackalloc byte[8];
        foreach (BaseTerm arg in args)
        {
            switch (arg)
            {
                case Constant c:
                    BinaryPrimitives.WriteUInt64LittleEndian(buf, c.Hash());
                    h = Write(h, buf);
                    break;
                case Variable v:
                    h = Write(h, Encoding.UTF8.GetBytes(v.Symbol));
                    break;
                case ApplyFn f:
                    BinaryPrimitives.WriteUInt64LittleEndian(buf, f.Hash());
                    h = Write(h, buf);
                    break;
            }
        }
        return h;

        static ulong Write(ulong h, ReadOnlySpan<byte> bytes)
        {
            foreach (byte b in bytes)
            {
                h *= FnvPrime64;
                h ^= b;
            }
            return h;
        }
    }

    /// <summary>Hashes a slice of constants.</summary>
    public static ulong HashConstants(IReadOnlyList<Constant> constants)
    {
        if (constants.Count == 0)
        {
            return 0;
        }
        ulong h = constants[0].Hash();
        for (int i = 1; i < constants.Count; i++)
        {
            h = Combine(h, constants[i].Hash());
        }
        return h;
    }

    /// <summary>Computes a hash for a pair of constants; snd may be null.</summary>
    public static long FuzzyPairHash(Constant? fst, Constant? snd, ConstantType type)
    {
        ulong left = Combine((ulong)type, fst!.Hash());
        if (snd is null)
        {
            return unchecked((long)left);
        }
        return unchecked((long)Combine(left, snd.Hash()));
    }
}
