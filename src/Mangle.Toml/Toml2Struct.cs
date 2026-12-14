using System.Text;
using Mangle.Ast;
using Tommy;

namespace Mangle.Toml2Struct;

/// <summary>Converts TOML documents to Mangle constants (structs, lists, scalars).</summary>
/// <remarks>
/// Uses Tommy, a pure managed TOML 1.0 parser. The parser builds its own
/// reflection-free document tree, so this adapter stays Native AOT compatible.
/// </remarks>
public static class Toml2Struct
{
    /// <summary>Parses a TOML document and converts its root table to a Mangle struct.</summary>
    public static Constant TomlToStruct(string toml)
    {
        TomlTable table;
        try
        {
            table = TOML.Parse(new StringReader(toml));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            throw new MangleException($"invalid TOML: {e.Message}", e);
        }
        return TomlTableToStruct(table);
    }

    /// <summary>Parses UTF-8 TOML bytes and converts the root table to a Mangle struct.</summary>
    public static Constant TomlToStruct(ReadOnlySpan<byte> utf8) =>
        TomlToStruct(Encoding.UTF8.GetString(utf8));

    /// <summary>Converts one TOML value.</summary>
    public static Constant ConvertValue(TomlNode node)
    {
        switch (node)
        {
            case null:
                throw new MangleException("TOML has no null values");
            case TomlString s:
                return Constant.String(s.Value);
            case TomlInteger n:
                return Constant.Number(n.Value);
            case TomlFloat f:
                return Constant.Float64(f.Value);
            case TomlBoolean b:
                return b.Value ? Constant.TrueConstant : Constant.FalseConstant;
            case TomlDateTimeOffset dt:
                return Constant.Time(Nanos(dt.Value));
            case TomlDateTimeLocal dt:
                return Constant.Time(LocalNanos(dt));
            case TomlTable table:
                return TomlTableToStruct(table);
            case TomlArray array:
                return Constant.List(array.RawArray.Select(ConvertValue).ToList());
            default:
                throw new MangleException($"unsupported TOML value {node.GetType()}");
        }
    }

    private static Constant TomlTableToStruct(TomlTable table) =>
        Constant.Struct(table.Keys.Cast<string>().Select(key =>
            new KeyValuePair<Constant, Constant>(KeyConstant(key), ConvertValue(table[key]))));

    /// <summary>
    /// Maps a TOML key to a name constant. Keys outside the Mangle constant-character
    /// set are percent-encoded, so arbitrary TOML keys remain distinguishable:
    /// <c>a b</c> becomes <c>/a%20b</c>. An empty key becomes <c>/%00</c>.
    /// </summary>
    public static Constant KeyConstant(string key)
    {
        if (key.Length == 0)
        {
            return Constant.Name("/%00");
        }
        var sb = new StringBuilder(key.Length + 1);
        sb.Append('/');
        foreach (byte b in Encoding.UTF8.GetBytes(key))
        {
            if (IsSafe(b))
            {
                sb.Append((char)b);
            }
            else
            {
                sb.Append('%').Append(Hex(b >> 4)).Append(Hex(b & 0xf));
            }
        }
        return Constant.Name(sb.ToString());
    }

    // Mangle's CONSTANT_CHAR set: letters, digits, '.', '-', '_', '~', '%'.
    private static bool IsSafe(byte b) =>
        b is >= (byte)'a' and <= (byte)'z'
        or >= (byte)'A' and <= (byte)'Z'
        or >= (byte)'0' and <= (byte)'9'
        or (byte)'.' or (byte)'-' or (byte)'_' or (byte)'~' or (byte)'%';

    private static char Hex(int nibble) =>
        (char)(nibble < 10 ? '0' + nibble : 'A' - 10 + nibble);

    /// <summary>
    /// Local TOML date/time values have no offset. They are interpreted as UTC so
    /// conversion is deterministic and independent of the host time zone. A local
    /// time without a date is mapped to that time of day on 1970-01-01 UTC.
    /// </summary>
    private static long LocalNanos(TomlDateTimeLocal dt) =>
        dt.Style == TomlDateTimeLocal.DateTimeStyle.Time
            ? dt.Value.TimeOfDay.Ticks * 100
            : Nanos(new DateTimeOffset(DateTime.SpecifyKind(dt.Value, DateTimeKind.Utc)));

    private static long Nanos(DateTimeOffset dt)
    {
        long ticks = dt.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks;
        if (ticks > long.MaxValue / 100 || ticks < long.MinValue / 100)
        {
            throw new MangleException($"TOML timestamp {dt:O} is outside the range of Mangle time constants");
        }
        return ticks * 100;
    }
}
