using System.Globalization;
using System.Text;

namespace Mangle.Ast;

/// <summary>Describes the primitive type or shape of a constant.</summary>
public enum ConstantType
{
    /// <summary>A name constant.</summary>
    NameType,
    /// <summary>A string constant.</summary>
    StringType,
    /// <summary>A byte-string constant.</summary>
    BytesType,
    /// <summary>A number (int64) constant.</summary>
    NumberType,
    /// <summary>A float64 constant.</summary>
    Float64Type,
    /// <summary>A time instant constant (nanoseconds since the Unix epoch UTC).</summary>
    TimeType,
    /// <summary>A duration constant (nanoseconds).</summary>
    DurationType,
    /// <summary>A pair.</summary>
    PairShape,
    /// <summary>A list.</summary>
    ListShape,
    /// <summary>A map, represented as a list of (key, value) pairs.</summary>
    MapShape,
    /// <summary>A struct, represented as a list of (/field/name, value) pairs.</summary>
    StructShape,
}

/// <summary>
/// A constant symbol or a structured value (pair, list, map, struct).
/// </summary>
public sealed class Constant : BaseTerm, IEquatable<Constant>
{
    private Constant(ConstantType type, string symbol, long numValue, Constant? fst, Constant? snd)
    {
        Type = type;
        Symbol = symbol;
        NumValue = numValue;
        Fst = fst;
        Snd = snd;
    }

    /// <summary>The runtime type of this constant.</summary>
    public ConstantType Type { get; }

    /// <summary>The data for strings/bytes, otherwise the string representation.</summary>
    public string Symbol { get; }

    /// <summary>The number value, or a hash code of the value.</summary>
    public long NumValue { get; }

    /// <summary>First component (pair, list head, map entry, struct field).</summary>
    public Constant? Fst { get; }

    /// <summary>Second component (pair, list tail, map tail, struct tail).</summary>
    public Constant? Snd { get; }

    // Type-expression bounds.
    public static readonly Constant AnyBound = Name("/any");
    public static readonly Constant BotBound = Name("/bot");
    public static readonly Constant Float64Bound = Name("/float64");
    public static readonly Constant NameBound = Name("/name");
    public static readonly Constant StringBound = Name("/string");
    public static readonly Constant BytesBound = Name("/bytes");
    public static readonly Constant NumberBound = Name("/number");
    public static readonly Constant TimeBound = Name("/time");
    public static readonly Constant DurationBound = Name("/duration");

    public static readonly Constant TrueConstant = Name("/true");
    public static readonly Constant FalseConstant = Name("/false");

    /// <summary>The empty list.</summary>
    public static readonly Constant ListNil = new(ConstantType.ListShape, "", 0, null, null);
    /// <summary>The empty map.</summary>
    public static readonly Constant MapNil = new(ConstantType.MapShape, "", 0, null, null);
    /// <summary>The empty struct.</summary>
    public static readonly Constant StructNil = new(ConstantType.StructShape, "", 0, null, null);

    /// <summary>Constructs a name constant, validating that it starts with '/' and has no empty parts.</summary>
    public static Constant Name(string symbol)
    {
        if (symbol.Length <= 1)
        {
            throw new MangleException("constant symbol must be a non-empty string starting with '/'");
        }
        if (symbol[0] != '/')
        {
            throw new MangleException("constant symbol must start with '/'");
        }
        if (symbol.Contains('"'))
        {
            throw new MangleException($"this constructor does not handle string content \"{symbol}\"");
        }
        foreach (string part in symbol[1..].Split('/'))
        {
            if (part.Length == 0)
            {
                throw new MangleException($"constant symbol \"{symbol}\" contains empty part");
            }
        }
        return new Constant(ConstantType.NameType, symbol, unchecked((long)AstHash.Fnv64(symbol)), null, null);
    }

    /// <summary>Tries to construct a name constant.</summary>
    public static bool TryName(string symbol, out Constant? constant)
    {
        try
        {
            constant = Name(symbol);
            return true;
        }
        catch (MangleException)
        {
            constant = null;
            return false;
        }
    }

    public static Constant String(string str) =>
        new(ConstantType.StringType, str, unchecked((long)AstHash.Fnv64(str)), null, null);

    /// <summary>
    /// Constructs a byte-string constant. The bytes are stored as a Latin-1
    /// string so that every byte maps to exactly one character.
    /// </summary>
    public static Constant Bytes(ReadOnlySpan<byte> bytes) =>
        Bytes(Encoding.Latin1.GetString(bytes));

    /// <summary>Constructs a byte-string constant from its Latin-1 representation.</summary>
    public static Constant Bytes(string latin1String) =>
        new(ConstantType.BytesType, latin1String, unchecked((long)AstHash.Fnv64(Encoding.Latin1.GetBytes(latin1String))), null, null);

    /// <summary>Returns the raw bytes of a byte-string constant.</summary>
    public byte[] BytesValue()
    {
        if (Type != ConstantType.BytesType)
        {
            throw new MangleException($"not a bytes constant {this}");
        }
        return Encoding.Latin1.GetBytes(Symbol);
    }

    public static Constant Number(long num) => new(ConstantType.NumberType, "", num, null, null);

    public static Constant Float64(double value) =>
        new(ConstantType.Float64Type, "", BitConverter.DoubleToInt64Bits(value), null, null);

    /// <summary>Constructs a time instant constant from nanoseconds since the Unix epoch.</summary>
    public static Constant Time(long nanos) => new(ConstantType.TimeType, "", nanos, null, null);

    /// <summary>Constructs a duration constant from nanoseconds.</summary>
    public static Constant Duration(long nanos) => new(ConstantType.DurationType, "", nanos, null, null);

    public static Constant Pair(Constant fst, Constant snd) => Pair(ConstantType.PairShape, fst, snd);

    private static Constant Pair(ConstantType type, Constant fst, Constant snd) =>
        new(type, "", AstHash.FuzzyPairHash(fst, snd, type), fst, snd);

    public static Constant ListCons(Constant fst, Constant snd) => Pair(ConstantType.ListShape, fst, snd);

    public static Constant MapCons(Constant key, Constant value, Constant rest)
    {
        Constant entry = Pair(ConstantType.PairShape, key, value);
        return Pair(ConstantType.MapShape, entry, rest);
    }

    public static Constant StructCons(Constant label, Constant value, Constant rest)
    {
        Constant entry = Pair(ConstantType.PairShape, label, value);
        return Pair(ConstantType.StructShape, entry, rest);
    }

    /// <summary>Constructs a list constant.</summary>
    public static Constant List(IReadOnlyList<Constant>? constants)
    {
        Constant list = ListNil;
        if (constants is null)
        {
            return list;
        }
        for (int i = constants.Count - 1; i >= 0; i--)
        {
            list = ListCons(constants[i], list);
        }
        return list;
    }

    /// <summary>Constructs a map constant.</summary>
    public static Constant Map(IEnumerable<KeyValuePair<Constant, Constant>> kvMap)
    {
        List<KeyValuePair<Constant, Constant>> entries = kvMap.ToList();
        Constant m = MapNil;
        foreach (int i in SortedIndices(entries.Select(e => e.Key).ToList()))
        {
            m = MapCons(entries[i].Key, entries[i].Value, m);
        }
        return m;
    }

    /// <summary>Constructs a struct constant. Labels must be sorted.</summary>
    public static Constant Struct(IEnumerable<KeyValuePair<Constant, Constant>> kvMap)
    {
        List<KeyValuePair<Constant, Constant>> entries = kvMap.ToList();
        Constant m = StructNil;
        foreach (int i in SortedIndices(entries.Select(e => e.Key).ToList()))
        {
            m = StructCons(entries[i].Key, entries[i].Value, m);
        }
        return m;
    }

    public string NameValue()
    {
        if (Type != ConstantType.NameType)
        {
            throw new MangleException($"not a name constant {this}");
        }
        return Symbol;
    }

    public bool TryNameValue(out string value)
    {
        value = Symbol;
        return Type == ConstantType.NameType;
    }

    public string StringValue()
    {
        if (Type != ConstantType.StringType)
        {
            throw new MangleException($"not a string constant {this}");
        }
        return Symbol;
    }

    public bool TryStringValue(out string value)
    {
        value = Symbol;
        return Type == ConstantType.StringType;
    }

    public long NumberValue()
    {
        if (Type != ConstantType.NumberType)
        {
            throw new MangleException($"not a number constant {this}");
        }
        return NumValue;
    }

    public bool TryNumberValue(out long value)
    {
        value = NumValue;
        return Type == ConstantType.NumberType;
    }

    public double Float64Value()
    {
        if (Type != ConstantType.Float64Type)
        {
            throw new MangleException($"not a float64 constant {this}");
        }
        return BitConverter.Int64BitsToDouble(NumValue);
    }

    public bool TryFloat64Value(out double value)
    {
        value = BitConverter.Int64BitsToDouble(NumValue);
        return Type == ConstantType.Float64Type;
    }

    public long TimeValue()
    {
        if (Type != ConstantType.TimeType)
        {
            throw new MangleException($"not a time constant {this}");
        }
        return NumValue;
    }

    public bool TryTimeValue(out long value)
    {
        value = NumValue;
        return Type == ConstantType.TimeType;
    }

    public long DurationValue()
    {
        if (Type != ConstantType.DurationType)
        {
            throw new MangleException($"not a duration constant {this}");
        }
        return NumValue;
    }

    public bool TryDurationValue(out long value)
    {
        value = NumValue;
        return Type == ConstantType.DurationType;
    }

    public (Constant First, Constant Second) PairValue()
    {
        if (Type != ConstantType.PairShape)
        {
            throw new MangleException($"not a pair value {this}");
        }
        return (Fst!, Snd!);
    }

    public (Constant Head, Constant Tail) ConsValue()
    {
        if (Type != ConstantType.ListShape || IsListNil)
        {
            throw new MangleException($"not a cons value {this}");
        }
        return (Fst!, Snd!);
    }

    /// <summary>Enumerates list elements. Throws if this is not a list.</summary>
    public IEnumerable<Constant> ListValues()
    {
        if (Type != ConstantType.ListShape)
        {
            throw new MangleException($"not a list constant {this}");
        }
        for (Constant c = this; !c.IsListNil; c = c.Snd!)
        {
            yield return c.Fst!;
        }
    }

    /// <summary>Enumerates map entries. Throws if this is not a map.</summary>
    public IEnumerable<KeyValuePair<Constant, Constant>> MapValues()
    {
        if (Type != ConstantType.MapShape)
        {
            throw new MangleException($"not a map constant {this}");
        }
        for (Constant c = this; !c.IsMapNil; c = c.Snd!)
        {
            Constant p = c.Fst!;
            if (p.Type != ConstantType.PairShape)
            {
                throw new MangleException($"not a map entry {p}");
            }
            yield return new KeyValuePair<Constant, Constant>(p.Fst!, p.Snd!);
        }
    }

    /// <summary>Enumerates struct fields. Throws if this is not a struct.</summary>
    public IEnumerable<KeyValuePair<Constant, Constant>> StructValues()
    {
        if (Type != ConstantType.StructShape)
        {
            throw new MangleException($"not a struct constant {this}");
        }
        for (Constant c = this; !c.IsStructNil; c = c.Snd!)
        {
            Constant p = c.Fst!;
            if (p.Type != ConstantType.PairShape)
            {
                throw new MangleException($"not a struct field {p}");
            }
            yield return new KeyValuePair<Constant, Constant>(p.Fst!, p.Snd!);
        }
    }

    public bool IsListNil => Type == ConstantType.ListShape && Fst is null;
    public bool IsMapNil => Type == ConstantType.MapShape && Fst is null;
    public bool IsStructNil => Type == ConstantType.StructShape && Fst is null;

    public override string ToString()
    {
        switch (Type)
        {
            case ConstantType.NameType:
                return Symbol;
            case ConstantType.StringType:
                return "\"" + Serde.Escape(Symbol, false) + "\"";
            case ConstantType.BytesType:
                return "b\"" + Serde.Escape(Symbol, true) + "\"";
            case ConstantType.NumberType:
                return Formatting.FormatNumber(NumValue);
            case ConstantType.Float64Type:
                return Formatting.FormatFloat64(BitConverter.Int64BitsToDouble(NumValue));
            case ConstantType.TimeType:
                return $"fn:time:parse_rfc3339(\"{Formatting.FormatTime(NumValue)}\")";
            case ConstantType.DurationType:
                return $"fn:duration:parse(\"{Formatting.FormatDuration(NumValue)}\")";
            case ConstantType.PairShape:
                return $"fn:pair({Fst}, {Snd})";
            case ConstantType.ListShape:
            {
                if (IsListNil)
                {
                    return "[]";
                }
                var sb = new StringBuilder("[");
                sb.Append(Fst);
                for (Constant c = Snd!; !c.IsListNil; c = c.Snd!)
                {
                    sb.Append(", ").Append(c.Fst);
                }
                return sb.Append(']').ToString();
            }
            case ConstantType.MapShape:
            {
                if (IsMapNil)
                {
                    return "fn:map()";
                }
                var sb = new StringBuilder("[");
                sb.Append(Fst!.Fst).Append(" : ").Append(Fst.Snd);
                for (Constant c = Snd!; !c.IsMapNil; c = c.Snd!)
                {
                    sb.Append(", ").Append(c.Fst!.Fst).Append(" : ").Append(c.Fst.Snd);
                }
                return sb.Append(']').ToString();
            }
            case ConstantType.StructShape:
            {
                if (IsStructNil)
                {
                    return "{}";
                }
                var sb = new StringBuilder("{");
                sb.Append(Fst!.Fst).Append(" : ").Append(Fst.Snd);
                for (Constant c = Snd!; !c.IsStructNil; c = c.Snd!)
                {
                    sb.Append(", ").Append(c.Fst!.Fst).Append(" : ").Append(c.Fst.Snd);
                }
                return sb.Append('}').ToString();
            }
            default:
                return "?";
        }
    }

    /// <summary>Like <see cref="ToString"/> but without escaping Unicode characters.</summary>
    public string DisplayString()
    {
        switch (Type)
        {
            case ConstantType.NameType:
                return Symbol;
            case ConstantType.StringType:
                return "\"" + Symbol + "\"";
            case ConstantType.BytesType:
                return "b\"" + Symbol + "\"";
            case ConstantType.NumberType:
                return Formatting.FormatNumber(NumValue);
            case ConstantType.Float64Type:
                return Formatting.FormatFloat64(BitConverter.Int64BitsToDouble(NumValue));
            case ConstantType.TimeType:
                return Formatting.FormatTime(NumValue);
            case ConstantType.DurationType:
                return Formatting.FormatDuration(NumValue);
            case ConstantType.PairShape:
                return $"fn:pair({Fst!.DisplayString()}, {Snd!.DisplayString()})";
            case ConstantType.ListShape:
            {
                if (IsListNil)
                {
                    return "[]";
                }
                var sb = new StringBuilder("[");
                sb.Append(Fst!.DisplayString());
                for (Constant c = Snd!; !c.IsListNil; c = c.Snd!)
                {
                    sb.Append(", ").Append(c.Fst!.DisplayString());
                }
                return sb.Append(']').ToString();
            }
            case ConstantType.MapShape:
            {
                if (IsMapNil)
                {
                    return "fn:map()";
                }
                var sb = new StringBuilder("[");
                sb.Append(Fst!.Fst!.DisplayString()).Append(" : ").Append(Fst.Snd!.DisplayString());
                for (Constant c = Snd!; !c.IsMapNil; c = c.Snd!)
                {
                    sb.Append(", ").Append(c.Fst!.Fst!.DisplayString()).Append(" : ").Append(c.Fst.Snd!.DisplayString());
                }
                return sb.Append(']').ToString();
            }
            case ConstantType.StructShape:
            {
                if (IsStructNil)
                {
                    return "{}";
                }
                var sb = new StringBuilder("{");
                sb.Append(Fst!.Fst!.DisplayString()).Append(" : ").Append(Fst.Snd!.DisplayString());
                for (Constant c = Snd!; !c.IsStructNil; c = c.Snd!)
                {
                    sb.Append(", ").Append(c.Fst!.Fst!.DisplayString()).Append(" : ").Append(c.Fst.Snd!.DisplayString());
                }
                return sb.Append('}').ToString();
            }
            default:
                return "?";
        }
    }

    public bool Equals(Term? other) => other is Constant c && Equals(c);

    public bool Equals(Constant? other)
    {
        if (other is null)
        {
            return false;
        }
        if (ReferenceEquals(this, other))
        {
            return true;
        }
        if (Type != other.Type || NumValue != other.NumValue)
        {
            return false;
        }
        switch (Type)
        {
            case ConstantType.NameType:
            case ConstantType.StringType:
            case ConstantType.BytesType:
                return string.Equals(Symbol, other.Symbol, StringComparison.Ordinal);
            case ConstantType.NumberType:
            case ConstantType.Float64Type:
            case ConstantType.TimeType:
            case ConstantType.DurationType:
                return true;
            case ConstantType.PairShape:
                return Fst!.Equals(other.Fst) && Snd!.Equals(other.Snd);
            case ConstantType.ListShape:
            case ConstantType.MapShape:
                if (Fst is null || other.Fst is null)
                {
                    return Fst is null && other.Fst is null;
                }
                return Fst.Equals(other.Fst) && Snd!.Equals(other.Snd);
            case ConstantType.StructShape:
                if (Fst is null || other.Fst is null)
                {
                    return Fst is null && other.Fst is null;
                }
                return Fst.Equals(other.Fst) && Snd!.Equals(other.Snd);
            default:
                return false;
        }
    }

    public override bool Equals(object? obj) => obj is Constant c && Equals(c);

    public override int GetHashCode()
    {
        long v = NumValue;
        return unchecked((int)v ^ (int)(v >> 32));
    }

    public ulong Hash() => unchecked((ulong)NumValue);

    public Term ApplySubst(Subst? subst) => this;

    public BaseTerm ApplySubstBase(Subst? subst) => this;

    /// <summary>Compares two lists of constants element-wise.</summary>
    public static bool EqualsConstants(IReadOnlyList<Constant> left, IReadOnlyList<Constant> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }
        for (int i = 0; i < left.Count; i++)
        {
            if (!left[i].Equals(right[i]))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>Sorts keys by hash and returns the resulting index permutation.</summary>
    public static int[] SortedIndices(IReadOnlyList<Constant> keys)
    {
        var hashes = new ulong[keys.Count];
        var index = new int[keys.Count];
        for (int i = 0; i < keys.Count; i++)
        {
            index[i] = i;
            hashes[i] = keys[i].Hash();
        }
        // OrderBy is stable, like sort.Stable.
        return index.OrderBy(i => hashes[i]).ToArray();
    }
}
