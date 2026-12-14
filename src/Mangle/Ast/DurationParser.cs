using System.Globalization;

namespace Mangle.Ast;

/// <summary>Parses Go-style duration strings such as "1h30m", "500ms" and "7d".</summary>
public static class DurationParser
{
    /// <summary>
    /// Parses a duration string and returns nanoseconds. Supports the units
    /// used by Go's time.ParseDuration. Days are supported separately by
    /// <see cref="ParseWithDays"/>, mirroring the parser's temporal bounds.
    /// </summary>
    public static long Parse(string s)
    {
        if (string.IsNullOrEmpty(s))
        {
            throw new MangleException("empty duration string");
        }

        int index = 0;
        bool negative = false;
        if (index < s.Length && (s[index] == '+' || s[index] == '-'))
        {
            negative = s[index] == '-';
            index++;
        }

        if (index == s.Length)
        {
            throw new MangleException($"invalid duration \"{s}\"");
        }

        if (s[index] == '0' && index + 1 == s.Length)
        {
            return 0;
        }

        decimal totalNanos = 0m;
        bool sawUnit = false;
        while (index < s.Length)
        {
            int start = index;
            while (index < s.Length && char.IsAsciiDigit(s[index]))
            {
                index++;
            }
            string whole = s[start..index];
            string frac = string.Empty;
            if (index < s.Length && s[index] == '.')
            {
                index++;
                int fracStart = index;
                while (index < s.Length && char.IsAsciiDigit(s[index]))
                {
                    index++;
                }
                frac = s[fracStart..index];
            }

            if (whole.Length == 0 && frac.Length == 0)
            {
                throw new MangleException($"invalid duration \"{s}\"");
            }
            if (index >= s.Length)
            {
                throw new MangleException($"missing unit in duration \"{s}\"");
            }

            long unitNanos;
            if (s.AsSpan(index).StartsWith("ns"))
            {
                unitNanos = 1L;
                index += 2;
            }
            else if (s.AsSpan(index).StartsWith("us") || s.AsSpan(index).StartsWith("\u00b5s") || s.AsSpan(index).StartsWith("\u03bcs"))
            {
                unitNanos = 1_000L;
                index += 2;
            }
            else if (s.AsSpan(index).StartsWith("ms"))
            {
                unitNanos = 1_000_000L;
                index += 2;
            }
            else if (s[index] == 's')
            {
                unitNanos = 1_000_000_000L;
                index++;
            }
            else if (s[index] == 'm')
            {
                unitNanos = 60L * 1_000_000_000L;
                index++;
            }
            else if (s[index] == 'h')
            {
                unitNanos = 3600L * 1_000_000_000L;
                index++;
            }
            else
            {
                throw new MangleException($"unknown unit in duration \"{s}\"");
            }
            sawUnit = true;

            decimal value = whole.Length == 0 ? 0m : decimal.Parse(whole, CultureInfo.InvariantCulture);
            if (frac.Length > 0)
            {
                value += decimal.Parse("0." + frac, CultureInfo.InvariantCulture);
            }
            totalNanos += value * unitNanos;
        }

        if (!sawUnit)
        {
            throw new MangleException($"missing unit in duration \"{s}\"");
        }

        long result = (long)decimal.Truncate(totalNanos);
        return negative ? -result : result;
    }

    /// <summary>
    /// Parses a duration string as used by temporal bounds: a trailing "d"
    /// denotes days (converted to 24 hours), everything else follows
    /// Go's time.ParseDuration.
    /// </summary>
    public static long ParseWithDays(string s)
    {
        if (string.IsNullOrEmpty(s))
        {
            throw new MangleException("empty duration string");
        }
        if (s.EndsWith('d'))
        {
            string daysStr = s[..^1];
            if (!long.TryParse(daysStr, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long days))
            {
                throw new MangleException($"invalid duration days: {daysStr}");
            }
            return checked(days * 24L * 3600L * 1_000_000_000L);
        }
        return Parse(s);
    }

    /// <summary>Parses an ISO 8601 timestamp, returning a UTC offset.</summary>
    public static DateTimeOffset ParseTimestamp(string s)
    {
        string[] formats =
        [
            "yyyy-MM-dd'T'HH:mm:ss'Z'",
            "yyyy-MM-dd'T'HH:mm:ss",
            "yyyy-MM-dd",
        ];
        foreach (string format in formats)
        {
            if (DateTime.TryParseExact(s, format, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTime dt))
            {
                return new DateTimeOffset(DateTime.SpecifyKind(dt, DateTimeKind.Utc));
            }
        }
        throw new MangleException($"unable to parse timestamp: {s}");
    }
}
