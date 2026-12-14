using System.Globalization;
using System.Text;

namespace Mangle.Ast;

/// <summary>
/// Value formatting helpers that match Go's output, because Mangle constants
/// round-trip through their string representation.
/// </summary>
public static class Formatting
{
    public static string FormatNumber(long num) => num.ToString(CultureInfo.InvariantCulture);

    public static string FormatFloat64(double value)
    {
        if (double.IsNaN(value))
        {
            return "NaN";
        }
        if (double.IsPositiveInfinity(value))
        {
            return "+Inf";
        }
        if (double.IsNegativeInfinity(value))
        {
            return "-Inf";
        }

        // Go's strconv.FormatFloat(v, 'f', -1, 64): shortest repr, no exponent.
        string repr = value.ToString("R", CultureInfo.InvariantCulture);
        return ExpandExponent(repr);
    }

    /// <summary>Formats nanoseconds since the Unix epoch as RFC 3339 nano (UTC).</summary>
    public static string FormatTime(long nanos)
    {
        long ticks = Math.DivRem(nanos, 100, out long rem);
        if (rem < 0)
        {
            rem += 100;
            ticks -= 1;
        }
        DateTime dt = DateTime.UnixEpoch.AddTicks(ticks);
        var sb = new StringBuilder(35);
        sb.Append(dt.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture));
        long fractionNanos = dt.Ticks % TimeSpan.TicksPerSecond * 100 + rem;
        if (fractionNanos > 0)
        {
            string digits = fractionNanos.ToString("D9", CultureInfo.InvariantCulture).TrimEnd('0');
            sb.Append('.').Append(digits);
        }
        sb.Append('Z');
        return sb.ToString();
    }

    /// <summary>
    /// Formats a duration in nanoseconds the way Go's time.Duration.String does.
    /// </summary>
    public static string FormatDuration(long nanos)
    {
        if (nanos == 0)
        {
            return "0s";
        }

        bool neg = nanos < 0;
        // Work with the magnitude as an unsigned number so that long.MinValue works.
        ulong u = neg ? unchecked((ulong)(-(nanos + 1)) + 1UL) : (ulong)nanos;
        string body;

        const ulong Second = 1_000_000_000UL;
        const ulong Millisecond = 1_000_000UL;
        const ulong Microsecond = 1_000UL;

        if (u < Second)
        {
            // Sub-second durations use ns, us or ms.
            int prec;
            string unit;
            if (u < Microsecond)
            {
                prec = 0;
                unit = "ns";
            }
            else if (u < Millisecond)
            {
                prec = 3;
                unit = "\u00b5s";
            }
            else
            {
                prec = 6;
                unit = "ms";
            }
            body = FormatFractional(u, prec) + unit;
        }
        else
        {
            ulong seconds = u / Second;
            ulong frac = u % Second;
            var sb = new StringBuilder();
            sb.Append(seconds % 60);
            sb.Append('s');
            ulong minutes = seconds / 60;
            if (minutes > 0)
            {
                sb.Insert(0, "m").Insert(0, (minutes % 60).ToString(CultureInfo.InvariantCulture));
                ulong hours = minutes / 60;
                if (hours > 0)
                {
                    sb.Insert(0, "h").Insert(0, hours.ToString(CultureInfo.InvariantCulture));
                }
            }
            body = FormatFraction(frac, 9) + sb;
        }

        return neg ? "-" + body : body;
    }

    // Splits off the last `prec` decimal digits of value as a trimmed fraction,
    // exactly like Go's fmtFrac.
    private static string FormatFractional(ulong value, int prec)
    {
        ulong div = 1;
        for (int i = 0; i < prec; i++)
        {
            div *= 10;
        }
        ulong whole = value / div;
        string result = whole.ToString(CultureInfo.InvariantCulture);
        if (prec == 0 || value % div == 0)
        {
            return result;
        }
        string digits = (value % div)
            .ToString("D" + prec.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)
            .TrimEnd('0');
        return result + "." + digits;
    }

    private static string FormatFraction(ulong frac, int prec)
    {
        if (frac == 0 || prec == 0)
        {
            return string.Empty;
        }
        string digits = frac.ToString("D" + prec.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)
            .TrimEnd('0');
        return digits.Length == 0 ? string.Empty : "." + digits;
    }

    private static string ExpandExponent(string repr)
    {
        int e = repr.IndexOfAny(['e', 'E']);
        if (e < 0)
        {
            return repr;
        }

        string mantissa = repr[..e];
        int exponent = int.Parse(repr[(e + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        bool negative = mantissa.StartsWith('-');
        if (negative)
        {
            mantissa = mantissa[1..];
        }

        int dot = mantissa.IndexOf('.');
        string digits = dot >= 0 ? mantissa.Remove(dot, 1) : mantissa;
        int intLen = dot >= 0 ? dot : mantissa.Length;
        int pointPos = intLen + exponent;
        string result;
        if (pointPos <= 0)
        {
            result = "0." + new string('0', -pointPos) + digits.TrimEnd('0');
        }
        else if (pointPos >= digits.Length)
        {
            result = digits + new string('0', pointPos - digits.Length);
        }
        else
        {
            result = digits[..pointPos] + "." + digits[pointPos..];
        }
        if (result.EndsWith('.'))
        {
            result = result[..^1];
        }
        return negative ? "-" + result : result;
    }
}
