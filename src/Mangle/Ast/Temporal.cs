using System.Globalization;

namespace Mangle.Ast;

/// <summary>The kind of temporal bound.</summary>
public enum TemporalBoundType
{
    /// <summary>A concrete point in time.</summary>
    TimestampBound,
    /// <summary>A variable to be bound during evaluation.</summary>
    VariableBound,
    /// <summary>Negative infinity.</summary>
    NegativeInfinityBound,
    /// <summary>Positive infinity.</summary>
    PositiveInfinityBound,
    /// <summary>The current evaluation time.</summary>
    NowBound,
    /// <summary>A relative duration.</summary>
    DurationTemporalBound,
}

/// <summary>
/// A point in time: a concrete timestamp, a variable, an infinity, "now", or
/// a relative duration.
/// </summary>
public readonly record struct TemporalBound(TemporalBoundType Type, long Timestamp = 0, Variable Variable = default)
{
    public static TemporalBound FromTimestamp(DateTimeOffset t) =>
        new(TemporalBoundType.TimestampBound, (t.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100);

    public static TemporalBound FromTime(DateTime t) => FromTimestamp(new DateTimeOffset(t.ToUniversalTime(), TimeSpan.Zero));

    public static TemporalBound FromDuration(TimeSpan d) => new(TemporalBoundType.DurationTemporalBound, d.Ticks * 100);

    public static TemporalBound NewVariableBound(Variable v) => new(TemporalBoundType.VariableBound, 0, v);

    public static TemporalBound NegativeInfinity() => new(TemporalBoundType.NegativeInfinityBound);

    public static TemporalBound PositiveInfinity() => new(TemporalBoundType.PositiveInfinityBound);

    public static TemporalBound Now() => new(TemporalBoundType.NowBound);

    /// <summary>The time value for a timestamp bound; Unix epoch for other bounds.</summary>
    public DateTimeOffset Time()
    {
        if (Type != TemporalBoundType.TimestampBound)
        {
            return DateTimeOffset.UnixEpoch;
        }
        return DateTimeOffset.UnixEpoch.AddTicks(Timestamp / 100);
    }

    public override string ToString()
    {
        return Type switch
        {
            TemporalBoundType.TimestampBound =>
                DateTimeOffset.UnixEpoch.AddTicks(Timestamp / 100)
                    .UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
            TemporalBoundType.VariableBound => Variable.ToString(),
            TemporalBoundType.NegativeInfinityBound or TemporalBoundType.PositiveInfinityBound => "_",
            TemporalBoundType.NowBound => "now",
            _ => "?",
        };
    }
}

/// <summary>An inclusive time interval [Start, End].</summary>
public readonly record struct Interval(TemporalBound Start, TemporalBound End)
{
    /// <summary>Creates an interval, normalizing inverted infinities.</summary>
    public static Interval New(TemporalBound start, TemporalBound end)
    {
        if (start.Type == TemporalBoundType.PositiveInfinityBound)
        {
            start = TemporalBound.NegativeInfinity();
        }
        if (end.Type == TemporalBoundType.NegativeInfinityBound)
        {
            end = TemporalBound.PositiveInfinity();
        }
        return new Interval(start, end);
    }

    public static Interval NewPoint(DateTimeOffset t)
    {
        TemporalBound bound = TemporalBound.FromTimestamp(t);
        return new Interval(bound, bound);
    }

    public static Interval Eternal() =>
        new(TemporalBound.NegativeInfinity(), TemporalBound.PositiveInfinity());

    public bool IsEternal =>
        Start.Type == TemporalBoundType.NegativeInfinityBound &&
        End.Type == TemporalBoundType.PositiveInfinityBound;

    public bool IsPoint => Start.Equals(End);

    public override string ToString()
    {
        if (IsEternal)
        {
            return string.Empty;
        }
        if (IsPoint)
        {
            return $"@[{Start}]";
        }
        return $"@[{Start}, {End}]";
    }

    public bool Contains(DateTimeOffset t)
    {
        long tNano = (t.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100;

        switch (Start.Type)
        {
            case TemporalBoundType.TimestampBound:
                if (tNano < Start.Timestamp)
                {
                    return false;
                }
                break;
            case TemporalBoundType.PositiveInfinityBound:
                return false;
            case TemporalBoundType.VariableBound:
                return false;
        }

        switch (End.Type)
        {
            case TemporalBoundType.TimestampBound:
                if (tNano > End.Timestamp)
                {
                    return false;
                }
                break;
            case TemporalBoundType.NegativeInfinityBound:
                return false;
            case TemporalBoundType.VariableBound:
                return false;
        }

        return true;
    }

    public bool Overlaps(Interval other)
    {
        if (End.Type == TemporalBoundType.TimestampBound && other.Start.Type == TemporalBoundType.TimestampBound)
        {
            if (End.Timestamp < other.Start.Timestamp)
            {
                return false;
            }
        }
        if (other.End.Type == TemporalBoundType.TimestampBound && Start.Type == TemporalBoundType.TimestampBound)
        {
            if (other.End.Timestamp < Start.Timestamp)
            {
                return false;
            }
        }
        return true;
    }
}

/// <summary>The kind of metric temporal operator.</summary>
public enum TemporalOperatorType
{
    /// <summary>True at some point in the past interval: &lt;-[duration].</summary>
    DiamondMinus,
    /// <summary>True continuously throughout the past interval: [-[duration].</summary>
    BoxMinus,
    /// <summary>True at some point in the future interval: &lt;+[duration].</summary>
    DiamondPlus,
    /// <summary>True continuously throughout the future interval: [+[duration].</summary>
    BoxPlus,
}

/// <summary>A metric temporal operator applied to a literal.</summary>
public readonly record struct TemporalOperator(TemporalOperatorType Type, Interval Interval)
{
    public override string ToString()
    {
        string prefix = Type switch
        {
            TemporalOperatorType.DiamondMinus => "<-",
            TemporalOperatorType.BoxMinus => "[-",
            TemporalOperatorType.DiamondPlus => "<+",
            TemporalOperatorType.BoxPlus => "[+",
            _ => "?",
        };
        return $"{prefix}[{Interval.Start}, {Interval.End}]";
    }
}

/// <summary>An atom with an optional temporal annotation.</summary>
public sealed class TemporalAtom : Term
{
    public TemporalAtom(Atom atom, Interval? interval)
    {
        Atom = atom;
        Interval = interval;
    }

    public Atom Atom { get; }

    /// <summary>Null means eternal (no temporal annotation).</summary>
    public Interval? Interval { get; }

    public override string ToString()
    {
        if (Interval is null || Interval.Value.IsEternal)
        {
            return Atom.ToString();
        }
        return Atom + Interval.Value.ToString();
    }

    public string DisplayString()
    {
        if (Interval is null || Interval.Value.IsEternal)
        {
            return Atom.DisplayString();
        }
        return Atom.DisplayString() + Interval.Value;
    }

    public bool Equals(Term? other)
    {
        if (other is not TemporalAtom ta || !Atom.Equals(ta.Atom))
        {
            return false;
        }
        if (Interval is null && ta.Interval is null)
        {
            return true;
        }
        if (Interval is null || ta.Interval is null)
        {
            return false;
        }
        return Interval.Value.Equals(ta.Interval.Value);
    }

    public override bool Equals(object? obj) => obj is TemporalAtom ta && Equals(ta);

    public override int GetHashCode() => HashCode.Combine(Atom, Interval);

    public Term ApplySubst(Subst? subst) =>
        new TemporalAtom((Atom)Atom.ApplySubst(subst), Interval);
}

/// <summary>A literal (atom or negated atom) with an optional temporal operator.</summary>
public sealed class TemporalLiteral : Term
{
    public TemporalLiteral(Term literal, TemporalOperator? op, Interval? interval)
    {
        Literal = literal;
        Operator = op;
        Interval = interval;
    }

    public Term Literal { get; }
    public TemporalOperator? Operator { get; }
    public Interval? Interval { get; }

    public override string ToString()
    {
        string prefix = Operator is { } op ? op + " " : string.Empty;
        return prefix + Literal + (Interval is { } i ? i.ToString() : string.Empty);
    }

    public bool Equals(Term? other)
    {
        if (other is not TemporalLiteral tl || !Literal.Equals(tl.Literal))
        {
            return false;
        }
        if ((Operator is null) != (tl.Operator is null))
        {
            return false;
        }
        if (Operator is { } op && !op.Equals(tl.Operator!.Value))
        {
            return false;
        }
        if ((Interval is null) != (tl.Interval is null))
        {
            return false;
        }
        return Interval is null || Interval.Value.Equals(tl.Interval!.Value);
    }

    public override bool Equals(object? obj) => obj is TemporalLiteral tl && Equals(tl);

    public override int GetHashCode() => HashCode.Combine(Literal, Operator, Interval);

    public Term ApplySubst(Subst? subst)
    {
        Term newLiteral = Literal.ApplySubst(subst);

        Interval? newInterval = null;
        if (Interval is { } interval)
        {
            TemporalBound newStart = interval.Start;
            if (newStart.Type == TemporalBoundType.VariableBound && subst?.Get(newStart.Variable) is { } repl)
            {
                if (repl is Constant { Type: ConstantType.NumberType } c)
                {
                    newStart = new TemporalBound(TemporalBoundType.TimestampBound, c.NumValue);
                }
                else if (repl is Variable v)
                {
                    newStart = TemporalBound.NewVariableBound(v);
                }
            }

            TemporalBound newEnd = interval.End;
            if (newEnd.Type == TemporalBoundType.VariableBound && subst?.Get(newEnd.Variable) is { } replEnd)
            {
                if (replEnd is Constant { Type: ConstantType.NumberType } c)
                {
                    newEnd = new TemporalBound(TemporalBoundType.TimestampBound, c.NumValue);
                }
                else if (replEnd is Variable v)
                {
                    newEnd = TemporalBound.NewVariableBound(v);
                }
            }

            newInterval = Mangle.Ast.Interval.New(newStart, newEnd);
        }

        return new TemporalLiteral(newLiteral, Operator, newInterval);
    }
}

/// <summary>Timezone helpers used by the Date/DateTime/DateInterval constructors.</summary>
public static class Timezones
{
    private static readonly object Sync = new();
    private static TimeZoneInfo _defaultTimezone = TimeZoneInfo.Utc;

    private static readonly IReadOnlyDictionary<string, string> Abbreviations = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["EST"] = "America/New_York",
        ["EDT"] = "America/New_York",
        ["CST"] = "America/Chicago",
        ["CDT"] = "America/Chicago",
        ["MST"] = "America/Denver",
        ["MDT"] = "America/Denver",
        ["PST"] = "America/Los_Angeles",
        ["PDT"] = "America/Los_Angeles",
        ["AKST"] = "America/Anchorage",
        ["AKDT"] = "America/Anchorage",
        ["HST"] = "Pacific/Honolulu",
        ["GMT"] = "Europe/London",
        ["BST"] = "Europe/London",
        ["CET"] = "Europe/Paris",
        ["CEST"] = "Europe/Paris",
        ["EET"] = "Europe/Helsinki",
        ["EEST"] = "Europe/Helsinki",
        ["JST"] = "Asia/Tokyo",
        ["KST"] = "Asia/Seoul",
        ["CST_CHINA"] = "Asia/Shanghai",
        ["IST"] = "Asia/Kolkata",
        ["AEST"] = "Australia/Sydney",
        ["AEDT"] = "Australia/Sydney",
        ["AWST"] = "Australia/Perth",
    };

    public static TimeZoneInfo ParseTimezone(string tz)
    {
        switch (tz.ToLowerInvariant())
        {
            case "utc":
            case "":
                return TimeZoneInfo.Utc;
            case "local":
                return TimeZoneInfo.Local;
        }

        string id = tz;
        if (Abbreviations.TryGetValue(tz.ToUpperInvariant(), out string? iana))
        {
            id = iana;
        }

        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (TimeZoneNotFoundException)
        {
            if (TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out string? windowsId))
            {
                return TimeZoneInfo.FindSystemTimeZoneById(windowsId);
            }
            throw;
        }
    }

    public static void SetTimezone(string tz)
    {
        TimeZoneInfo loc = ParseTimezone(tz);
        lock (Sync)
        {
            _defaultTimezone = loc;
        }
    }

    public static void MustSetTimezone(string tz)
    {
        try
        {
            SetTimezone(tz);
        }
        catch (Exception e)
        {
            throw new MangleException($"SetTimezone({tz}): {e.Message}", e);
        }
    }

    public static void SetDefaultTimezone(TimeZoneInfo? loc)
    {
        lock (Sync)
        {
            _defaultTimezone = loc ?? TimeZoneInfo.Utc;
        }
    }

    public static TimeZoneInfo GetDefaultTimezone()
    {
        lock (Sync)
        {
            return _defaultTimezone;
        }
    }

    /// <summary>Midnight of the given date in the default timezone.</summary>
    public static DateTimeOffset Date(int year, int month, int day) =>
        new(year, month, day, 0, 0, 0, GetDefaultTimezone().GetUtcOffset(new DateTime(year, month, day)));

    /// <summary>The given date and time in the default timezone.</summary>
    public static DateTimeOffset DateTime(int year, int month, int day, int hour, int minute) =>
        new(year, month, day, hour, minute, 0, GetDefaultTimezone().GetUtcOffset(new DateTime(year, month, day, hour, minute, 0)));

    public static DateTimeOffset DateTimeSec(int year, int month, int day, int hour, int minute, int second) =>
        new(year, month, day, hour, minute, second, GetDefaultTimezone().GetUtcOffset(new DateTime(year, month, day, hour, minute, second)));

    public static DateTimeOffset DateIn(int year, int month, int day, string tz)
    {
        TimeZoneInfo loc;
        try
        {
            loc = ParseTimezone(tz);
        }
        catch
        {
            loc = GetDefaultTimezone();
        }
        return new(year, month, day, 0, 0, 0, loc.GetUtcOffset(new DateTime(year, month, day)));
    }

    public static DateTimeOffset DateTimeIn(int year, int month, int day, int hour, int minute, string tz)
    {
        TimeZoneInfo loc;
        try
        {
            loc = ParseTimezone(tz);
        }
        catch
        {
            loc = GetDefaultTimezone();
        }
        return new(year, month, day, hour, minute, 0, loc.GetUtcOffset(new DateTime(year, month, day, hour, minute, 0)));
    }
}

public static class TemporalHelpers
{
    public static Interval TimeInterval(DateTimeOffset start, DateTimeOffset end) =>
        new(TemporalBound.FromTimestamp(start), TemporalBound.FromTimestamp(end));

    public static Interval DateInterval(
        int startYear, int startMonth, int startDay,
        int endYear, int endMonth, int endDay) =>
        TimeInterval(
            Timezones.Date(startYear, startMonth, startDay),
            Timezones.Date(endYear, endMonth, endDay));
}
