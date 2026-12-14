using System.Globalization;
using System.Text;
using Mangle.Ast;
using Mangle.Symbols;

namespace Mangle.Functional;

/// <summary>Evaluation of function expressions and reducers.</summary>
public static class Eval
{
    public const string DivisionByZero = "div by zero";

    /// <summary>Evaluates any apply-expression in b and applies the substitution.</summary>
    public static BaseTerm EvalExpr(BaseTerm b, Subst? subst)
    {
        if (b is not ApplyFn expr)
        {
            return b.ApplySubstBase(subst);
        }
        return EvalApplyFn(expr, subst);
    }

    /// <summary>Evaluates apply-expressions in args and applies the substitution.</summary>
    public static BaseTerm[] EvalExprsBase(IReadOnlyList<BaseTerm> args, Subst? subst)
    {
        var res = new BaseTerm[args.Count];
        for (int i = 0; i < args.Count; i++)
        {
            res[i] = EvalExpr(args[i], subst);
        }
        return res;
    }

    /// <summary>Evaluates apply-expressions in args, requiring all results to be constants.</summary>
    public static Constant[] EvalExprs(IReadOnlyList<BaseTerm> args, Subst? subst)
    {
        var res = new Constant[args.Count];
        for (int i = 0; i < args.Count; i++)
        {
            BaseTerm r = EvalExpr(args[i], subst);
            if (r is not Constant c)
            {
                throw new MangleException($"evaluation produced something that is not a value: {r} ({r.GetType()})");
            }
            res[i] = c;
        }
        return res;
    }

    /// <summary>Evaluates a built-in function application.</summary>
    public static Constant EvalApplyFn(ApplyFn applyFn, Subst? subst)
    {
        Constant[] evaluatedArgs = EvalExprs(applyFn.Args, subst);
        string symbol = applyFn.Function.Symbol;

        switch (symbol)
        {
            case "fn:list:append":
            {
                RequireCount(evaluatedArgs, 2, "list");
                List<Constant> listElems = evaluatedArgs[0].ListValues().ToList();
                listElems.Add(evaluatedArgs[1]);
                return Constant.List(listElems);
            }
            case "fn:list:contains":
            {
                RequireCount(evaluatedArgs, 2, "list");
                Constant elem = evaluatedArgs[1];
                return evaluatedArgs[0].ListValues().Any(c => c.Equals(elem))
                    ? Constant.TrueConstant
                    : Constant.FalseConstant;
            }
            case "fn:list:cons":
            {
                RequireCount(evaluatedArgs, 2, "list");
                Constant fst = evaluatedArgs[0];
                Constant snd = evaluatedArgs[1];
                if (snd.Type != ConstantType.ListShape)
                {
                    throw new MangleException($"second argument has to be a list, got {snd.Type}");
                }
                return Constant.ListCons(fst, snd);
            }
            case "fn:pair":
            {
                RequireCount(evaluatedArgs, 2, "list");
                return Constant.Pair(evaluatedArgs[0], evaluatedArgs[1]);
            }
            case "fn:list:len":
            {
                RequireCount(evaluatedArgs, 1, "list");
                return Constant.Number(evaluatedArgs[0].ListValues().LongCount());
            }
            case "fn:list":
                return Constant.List(evaluatedArgs);
            case "fn:map":
            {
                RequireEven(evaluatedArgs);
                var entries = new List<KeyValuePair<Constant, Constant>>();
                for (int i = 0; i < evaluatedArgs.Length; i += 2)
                {
                    entries.Add(new KeyValuePair<Constant, Constant>(evaluatedArgs[i], evaluatedArgs[i + 1]));
                }
                return Constant.Map(entries);
            }
            case "fn:struct":
            {
                RequireEven(evaluatedArgs);
                var entries = new List<KeyValuePair<Constant, Constant>>();
                for (int i = 0; i < evaluatedArgs.Length; i += 2)
                {
                    entries.Add(new KeyValuePair<Constant, Constant>(evaluatedArgs[i], evaluatedArgs[i + 1]));
                }
                return Constant.Struct(entries);
            }
            case "fn:tuple":
            {
                if (evaluatedArgs.Length == 1)
                {
                    return evaluatedArgs[0];
                }
                if (evaluatedArgs.Length == 0)
                {
                    throw new MangleException("expected at least 1 argument, got 0 argument(s)");
                }
                Constant tuple = Constant.Pair(evaluatedArgs[^2], evaluatedArgs[^1]);
                for (int i = evaluatedArgs.Length - 3; i >= 0; i--)
                {
                    tuple = Constant.Pair(evaluatedArgs[i], tuple);
                }
                return tuple;
            }
            case "fn:max":
            case "fn:float:max":
            case "fn:duration:max":
            case "fn:time:max":
            case "fn:min":
            case "fn:float:min":
            case "fn:duration:min":
            case "fn:time:min":
            case "fn:sum":
            case "fn:float:sum":
            case "fn:duration:sum":
            {
                RequireCount(evaluatedArgs, 1, "list");
                return ListReducers[symbol](evaluatedArgs[0].ListValues());
            }
            case "fn:number:to_string":
            {
                RequireCount(evaluatedArgs, 1, "argument");
                Constant val = evaluatedArgs[0];
                if (val.Type != ConstantType.NumberType)
                {
                    throw new MangleException("cannot convert to string: fn:number:to_string() only converts NumberType type");
                }
                return Constant.String(Formatting.FormatNumber(val.NumValue));
            }
            case "fn:float64:to_string":
            {
                RequireCount(evaluatedArgs, 1, "argument");
                Constant val = evaluatedArgs[0];
                if (val.Type != ConstantType.Float64Type)
                {
                    throw new MangleException("cannot convert to string: fn:float64:to_string() only converts Float64Type type");
                }
                return Constant.String(Formatting.FormatFloat64(val.Float64Value()));
            }
            case "fn:name:root":
            {
                RequireCount(evaluatedArgs, 1, "argument");
                Constant val = RequireName(evaluatedArgs[0], "cannot take root: fn:name:root() expects NameType type");
                int i = val.Symbol[1..].IndexOf('/');
                if (i == -1)
                {
                    return val;
                }
                return Constant.Name(val.Symbol[..(i + 1)]);
            }
            case "fn:name:tip":
            {
                RequireCount(evaluatedArgs, 1, "argument");
                Constant val = RequireName(evaluatedArgs[0], "cannot take tip: fn:name:tip() expects NameType type");
                int i = val.Symbol.LastIndexOf('/');
                if (i == 0)
                {
                    return val;
                }
                return Constant.Name(val.Symbol[i..]);
            }
            case "fn:name:list":
            {
                RequireCount(evaluatedArgs, 1, "argument");
                Constant val = RequireName(evaluatedArgs[0], "cannot convert to list: fn:name:list() expects NameType type");
                int i = val.Symbol.Length;
                int j = i;
                Constant list = Constant.ListNil;
                while (true)
                {
                    i--;
                    if (i == -1)
                    {
                        break;
                    }
                    if (val.Symbol[i] == '/')
                    {
                        Constant elem = Constant.Name(val.Symbol[i..j]);
                        list = Constant.ListCons(elem, list);
                        j = i;
                    }
                }
                return list;
            }
            case "fn:name:to_string":
            {
                RequireCount(evaluatedArgs, 1, "argument");
                Constant val = RequireName(evaluatedArgs[0], "cannot convert to string: fn:name:to_string() only converts NameType type");
                return Constant.String(val.Symbol);
            }
            case "fn:string:concat":
            {
                var values = new List<string>();
                for (int i = 0; i < evaluatedArgs.Length; i++)
                {
                    Constant res = EvalToString(evaluatedArgs[i]);
                    values.Add(res.Symbol);
                }
                return Constant.String(string.Concat(values));
            }
            case "fn:string:replace":
            {
                RequireCount(evaluatedArgs, 4, "argument");
                Constant provided = evaluatedArgs[0];
                Constant old = evaluatedArgs[1];
                Constant @new = evaluatedArgs[2];
                Constant count = evaluatedArgs[3];
                if (provided.Type != ConstantType.StringType)
                {
                    throw new MangleException("cannot string replace: fn:string:replace() expects StringType type for 1st argument");
                }
                if (old.Type != ConstantType.StringType)
                {
                    throw new MangleException("cannot string replace: fn:string:replace() expects StringType type for 2nd argument");
                }
                if (@new.Type != ConstantType.StringType)
                {
                    throw new MangleException("cannot string replace: fn:string:replace() expects StringType type for 3rd argument");
                }
                if (count.Type != ConstantType.NumberType)
                {
                    throw new MangleException("cannot string replace: fn:string:replace() expects NumberType type for 4th argument");
                }
                return Constant.String(ReplaceFirst(provided.Symbol, old.Symbol, @new.Symbol, (int)count.NumValue));
            }
            case "fn:list:get":
            {
                RequireCount(evaluatedArgs, 2, "argument");
                long index = evaluatedArgs[1].NumberValue();
                List<Constant> values = evaluatedArgs[0].ListValues().ToList();
                if (index < 0 || index >= values.Count)
                {
                    throw new MangleException($"index out of bounds: {index}");
                }
                return values[(int)index];
            }
            case "fn:map:get":
            {
                RequireCount(evaluatedArgs, 2, "argument");
                Constant lookupKey = evaluatedArgs[1];
                foreach (KeyValuePair<Constant, Constant> kv in evaluatedArgs[0].MapValues())
                {
                    if (kv.Key.Equals(lookupKey))
                    {
                        return kv.Value;
                    }
                }
                throw new MangleException($"key does not exist: {lookupKey}");
            }
            case "fn:struct:get":
            {
                RequireCount(evaluatedArgs, 2, "argument");
                Constant lookupField = evaluatedArgs[1];
                foreach (KeyValuePair<Constant, Constant> kv in evaluatedArgs[0].StructValues())
                {
                    if (kv.Key.Equals(lookupField))
                    {
                        return kv.Value;
                    }
                }
                throw new MangleException($"key does not exist: {lookupField}");
            }

            // Time functions.
            case "fn:time:now":
                return Constant.Time(Nanos(DateTimeOffset.UtcNow));
            case "fn:time:add":
            {
                RequireCount(evaluatedArgs, 2, "argument");
                return Constant.Time(evaluatedArgs[0].TimeValue() + evaluatedArgs[1].DurationValue());
            }
            case "fn:time:sub":
            {
                RequireCount(evaluatedArgs, 2, "argument");
                return Constant.Duration(evaluatedArgs[0].TimeValue() - evaluatedArgs[1].TimeValue());
            }
            case "fn:time:format":
            {
                RequireCount(evaluatedArgs, 2, "argument");
                long t = evaluatedArgs[0].TimeValue();
                string precision = RequireName(evaluatedArgs[1], "fn:time:format second argument must be a name constant").Symbol;
                return Constant.String(FormatWithPrecision(FromNanos(t), precision, t));
            }
            case "fn:time:format_civil":
            {
                RequireCount(evaluatedArgs, 3, "argument");
                long t = evaluatedArgs[0].TimeValue();
                string tz = evaluatedArgs[1].StringValue();
                string precision = RequireName(evaluatedArgs[2], "fn:time:format_civil third argument must be name constant").Symbol;
                TimeZoneInfo loc = LoadZone(tz, "fn:time:format_civil");
                return Constant.String(FormatWithPrecision(TimeZoneInfo.ConvertTime(FromNanos(t), loc), precision, t));
            }
            case "fn:time:parse_rfc3339":
            {
                RequireCount(evaluatedArgs, 1, "argument");
                string s = evaluatedArgs[0].StringValue();
                if (!DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset parsed))
                {
                    throw new MangleException($"fn:time:parse_rfc3339 failed: invalid timestamp {s}");
                }
                return Constant.Time(Nanos(parsed));
            }
            case "fn:time:parse_civil":
            {
                RequireCount(evaluatedArgs, 2, "argument");
                string s = evaluatedArgs[0].StringValue();
                string tz = evaluatedArgs[1].StringValue();
                TimeZoneInfo loc = LoadZone(tz, "fn:time:parse_civil");
                return Constant.Time(ParseCivil(s, loc));
            }
            case "fn:time:year":
                return Constant.Number(FromNanos(RequireTimeArg(evaluatedArgs, "fn:time:year")).UtcDateTime.Year);
            case "fn:time:month":
                return Constant.Number(FromNanos(RequireTimeArg(evaluatedArgs, "fn:time:month")).UtcDateTime.Month);
            case "fn:time:day":
                return Constant.Number(FromNanos(RequireTimeArg(evaluatedArgs, "fn:time:day")).UtcDateTime.Day);
            case "fn:time:hour":
                return Constant.Number(FromNanos(RequireTimeArg(evaluatedArgs, "fn:time:hour")).UtcDateTime.Hour);
            case "fn:time:minute":
                return Constant.Number(FromNanos(RequireTimeArg(evaluatedArgs, "fn:time:minute")).UtcDateTime.Minute);
            case "fn:time:second":
                return Constant.Number(FromNanos(RequireTimeArg(evaluatedArgs, "fn:time:second")).UtcDateTime.Second);
            case "fn:time:from_unix_nanos":
            {
                RequireCount(evaluatedArgs, 1, "argument");
                return Constant.Time(evaluatedArgs[0].NumberValue());
            }
            case "fn:time:to_unix_nanos":
            {
                RequireCount(evaluatedArgs, 1, "argument");
                return Constant.Number(evaluatedArgs[0].TimeValue());
            }
            case "fn:time:trunc":
            {
                RequireCount(evaluatedArgs, 2, "argument");
                long t = evaluatedArgs[0].TimeValue();
                string unit = RequireName(evaluatedArgs[1], "fn:time:trunc second argument must be a name constant").Symbol;
                long d = unit switch
                {
                    "/day" => 24L * 3600 * 1_000_000_000,
                    "/hour" => 3600L * 1_000_000_000,
                    "/minute" => 60L * 1_000_000_000,
                    "/second" => 1_000_000_000L,
                    "/millisecond" => 1_000_000L,
                    "/microsecond" => 1_000L,
                    "/nanosecond" => 1L,
                    _ => throw new MangleException($"fn:time:trunc unknown unit \"{unit}\""),
                };
                return Constant.Time(t - FloorMod(t, d));
            }
            case "fn:time:trunc_civil":
            {
                RequireCount(evaluatedArgs, 3, "argument");
                long t = evaluatedArgs[0].TimeValue();
                string tz = evaluatedArgs[1].StringValue();
                string unit = RequireName(evaluatedArgs[2], "fn:time:trunc_civil third argument must be a name constant").Symbol;
                TimeZoneInfo loc = LoadZone(tz, "fn:time:trunc_civil");
                DateTimeOffset tm = TimeZoneInfo.ConvertTime(FromNanos(t), loc);
                DateTime local = tm.DateTime;
                DateTime boundary = unit switch
                {
                    "/year" => new DateTime(local.Year, 1, 1, 0, 0, 0, DateTimeKind.Unspecified),
                    "/month" => new DateTime(local.Year, local.Month, 1, 0, 0, 0, DateTimeKind.Unspecified),
                    "/week" => local.Date.AddDays(-(((int)local.DayOfWeek + 6) % 7)),
                    "/day" => local.Date,
                    _ => throw new MangleException($"fn:time:trunc_civil unknown unit \"{unit}\""),
                };
                return Constant.Time(Nanos(WithZoneOffset(boundary, loc)));
            }
            case "fn:time:add_civil":
            {
                RequireCount(evaluatedArgs, 4, "argument");
                long t = evaluatedArgs[0].TimeValue();
                string tz = evaluatedArgs[1].StringValue();
                long n = evaluatedArgs[2].NumberValue();
                string unit = RequireName(evaluatedArgs[3], "fn:time:add_civil fourth argument must be a name constant").Symbol;
                TimeZoneInfo loc = LoadZone(tz, "fn:time:add_civil");
                DateTime local = TimeZoneInfo.ConvertTime(FromNanos(t), loc).DateTime;
                DateTime result = unit switch
                {
                    "/year" => AddYearsNormalized(local, (int)n),
                    "/month" => AddMonthsNormalized(local, (int)n),
                    "/week" => local.AddDays(7 * (int)n),
                    "/day" => local.AddDays((int)n),
                    _ => throw new MangleException($"fn:time:add_civil unknown unit \"{unit}\""),
                };
                return Constant.Time(Nanos(WithZoneOffset(result, loc)));
            }
            case "fn:time:weekday_civil":
            {
                RequireCount(evaluatedArgs, 2, "argument");
                long t = evaluatedArgs[0].TimeValue();
                string tz = evaluatedArgs[1].StringValue();
                TimeZoneInfo loc = LoadZone(tz, "fn:time:weekday_civil");
                DateTimeOffset tm = TimeZoneInfo.ConvertTime(FromNanos(t), loc);
                return Constant.Number(((int)tm.DayOfWeek + 6) % 7 + 1);
            }

            // Duration functions.
            case "fn:duration:add":
            {
                RequireCount(evaluatedArgs, 2, "argument");
                return Constant.Duration(evaluatedArgs[0].DurationValue() + evaluatedArgs[1].DurationValue());
            }
            case "fn:duration:mult":
            {
                RequireCount(evaluatedArgs, 2, "argument");
                return Constant.Duration(evaluatedArgs[0].DurationValue() * evaluatedArgs[1].NumberValue());
            }
            case "fn:duration:hours":
                return Constant.Float64(RequireDurationArg(evaluatedArgs, "fn:duration:hours") / 3.6e12);
            case "fn:duration:minutes":
                return Constant.Float64(RequireDurationArg(evaluatedArgs, "fn:duration:minutes") / 6e10);
            case "fn:duration:seconds":
                return Constant.Float64(RequireDurationArg(evaluatedArgs, "fn:duration:seconds") / 1e9);
            case "fn:duration:nanos":
                return Constant.Number(RequireDurationArg(evaluatedArgs, "fn:duration:nanos"));
            case "fn:duration:from_nanos":
            {
                RequireCount(evaluatedArgs, 1, "argument");
                return Constant.Duration(evaluatedArgs[0].NumberValue());
            }
            case "fn:duration:from_hours":
            {
                RequireCount(evaluatedArgs, 1, "argument");
                return Constant.Duration((long)(ValueAsFloat(evaluatedArgs[0]) * 3.6e12));
            }
            case "fn:duration:from_minutes":
            {
                RequireCount(evaluatedArgs, 1, "argument");
                return Constant.Duration((long)(ValueAsFloat(evaluatedArgs[0]) * 6e10));
            }
            case "fn:duration:from_seconds":
            {
                RequireCount(evaluatedArgs, 1, "argument");
                return Constant.Duration((long)(ValueAsFloat(evaluatedArgs[0]) * 1e9));
            }
            case "fn:duration:parse":
            {
                RequireCount(evaluatedArgs, 1, "argument");
                return Constant.Duration(DurationParser.Parse(evaluatedArgs[0].StringValue()));
            }

            // Interval functions, over pairs of time values.
            case "fn:interval:start":
            {
                RequireCount(evaluatedArgs, 1, "interval");
                if (evaluatedArgs[0].Type != ConstantType.PairShape)
                {
                    throw new MangleException($"expected pair (interval), got {evaluatedArgs[0].Type}");
                }
                return evaluatedArgs[0].PairValue().First;
            }
            case "fn:interval:end":
            {
                RequireCount(evaluatedArgs, 1, "interval");
                if (evaluatedArgs[0].Type != ConstantType.PairShape)
                {
                    throw new MangleException($"expected pair (interval), got {evaluatedArgs[0].Type}");
                }
                return evaluatedArgs[0].PairValue().Second;
            }
            case "fn:interval:duration":
            {
                RequireCount(evaluatedArgs, 1, "interval");
                if (evaluatedArgs[0].Type != ConstantType.PairShape)
                {
                    throw new MangleException($"expected pair (interval), got {evaluatedArgs[0].Type}");
                }
                (Constant start, Constant end) = evaluatedArgs[0].PairValue();
                long startNano = start.TimeValue();
                long endNano = end.TimeValue();
                if (startNano == long.MinValue || endNano == long.MaxValue)
                {
                    throw new MangleException("cannot compute duration of unbounded interval");
                }
                return Constant.Duration(endNano - startNano);
            }

            default:
                return EvalNumericApplyFn(applyFn, subst);
        }
    }

    /// <summary>Evaluates a numeric built-in function application.</summary>
    public static Constant EvalNumericApplyFn(ApplyFn applyFn, Subst? subst)
    {
        Constant[] args = EvalExprs(applyFn.Args, subst);
        switch (applyFn.Function.Symbol)
        {
            case "fn:div": return Constant.Number(EvalDiv(args));
            case "fn:mod": return Constant.Number(EvalMod(args));
            case "fn:mult": return Constant.Number(EvalMult(args));
            case "fn:plus": return Constant.Number(EvalPlus(args));
            case "fn:minus": return Constant.Number(EvalMinus(args));
            case "fn:float:div": return Constant.Float64(EvalFloatDiv(args));
            case "fn:float:mult": return Constant.Float64(EvalFloatMult(args));
            case "fn:sqrt":
                if (args.Length != 1)
                {
                    throw new MangleException($"expected 1 argument for sqrt, got {args.Length}");
                }
                return Constant.Float64(Math.Sqrt(ValueAsFloat(args[0])));
            case "fn:float:plus": return Constant.Float64(EvalFloatPlus(args));
            default:
                throw new MangleException($"unknown function {applyFn} in {applyFn.Function}");
        }
    }

    private static long EvalDiv(Constant[] args)
    {
        if (args.Length == 0)
        {
            throw new MangleException("empty argument list");
        }
        if (args.Length == 1)
        {
            long v = args[0].NumberValue();
            return v switch
            {
                0 => throw new MangleException(DivisionByZero),
                1 => 1,
                _ => 0,
            };
        }
        long res = args[0].NumberValue();
        foreach (Constant divisorConst in args.Skip(1))
        {
            long divisor = divisorConst.NumberValue();
            if (divisor == 0)
            {
                throw new MangleException(DivisionByZero);
            }
            res /= divisor;
            if (res == 0)
            {
                return 0;
            }
        }
        return res;
    }

    private static long EvalMod(Constant[] args)
    {
        if (args.Length != 2)
        {
            throw new MangleException($"expected 2 arguments for mod, got {args.Length}");
        }
        long x = args[0].NumberValue();
        long y = args[1].NumberValue();
        if (y == 0)
        {
            throw new MangleException(DivisionByZero);
        }
        return x % y;
    }

    private static double ValueAsFloat(Constant a) => a.Type switch
    {
        ConstantType.Float64Type => a.Float64Value(),
        ConstantType.NumberType => a.NumberValue(),
        _ => throw new MangleException($"unsupported non numeric type {a.Type}"),
    };

    private static double EvalFloatDiv(Constant[] args)
    {
        if (args.Length == 0)
        {
            throw new MangleException("empty argument list");
        }
        if (args.Length == 1)
        {
            double f = ValueAsFloat(args[0]);
            if (f == 0)
            {
                throw new MangleException(DivisionByZero);
            }
            return 1 / f;
        }
        double res = ValueAsFloat(args[0]);
        foreach (Constant divisorConst in args.Skip(1))
        {
            double divisor = ValueAsFloat(divisorConst);
            if (divisor == 0)
            {
                throw new MangleException(DivisionByZero);
            }
            res /= divisor;
        }
        return res;
    }

    private static double EvalFloatMult(Constant[] args)
    {
        double product = 1;
        foreach (Constant c in args)
        {
            product *= ValueAsFloat(c);
        }
        return product;
    }

    private static double EvalFloatPlus(Constant[] args)
    {
        double sum = 0;
        foreach (Constant c in args)
        {
            sum += ValueAsFloat(c);
        }
        return sum;
    }

    private static long EvalMult(Constant[] args)
    {
        long product = 1;
        foreach (Constant factor in args)
        {
            product *= factor.NumberValue();
        }
        return product;
    }

    private static long EvalPlus(Constant[] args)
    {
        long sum = 0;
        foreach (Constant num in args)
        {
            sum += num.NumberValue();
        }
        return sum;
    }

    private static long EvalMinus(Constant[] args)
    {
        if (args.Length == 0)
        {
            throw new MangleException("empty argument list");
        }
        long diff = args[0].NumberValue();
        if (args.Length == 1)
        {
            return -diff;
        }
        foreach (Constant num in args.Skip(1))
        {
            diff -= num.NumberValue();
        }
        return diff;
    }

    /// <summary>Evaluates a reducer (aggregation) function over rows.</summary>
    public static Constant EvalReduceFn(ApplyFn reduceFn, IReadOnlyList<ConstSubstList> rows)
    {
        IEnumerable<Constant> RowsFor(Variable v)
        {
            foreach (ConstSubstList subst in rows)
            {
                if (subst.Get(v) is Constant c)
                {
                    yield return c;
                }
            }
        }

        string symbol = reduceFn.Function.Symbol;
        switch (symbol)
        {
            case "fn:collect":
            case "fn:collect_distinct":
            {
                bool distinct = symbol == "fn:collect_distinct";
                Constant tuples = Constant.ListNil;
                var seen = new Dictionary<ulong, List<Constant>>();
                for (int i = rows.Count - 1; i >= 0; i--)
                {
                    ConstSubstList subst = rows[i];
                    var tuple = new List<BaseTerm>(reduceFn.Args.Count);
                    bool ok = true;
                    foreach (BaseTerm v in reduceFn.Args)
                    {
                        try
                        {
                            BaseTerm evaluated = EvalExpr(v, subst);
                            if (evaluated is not Constant constant)
                            {
                                ok = false;
                                break;
                            }
                            tuple.Add(constant);
                        }
                        catch (MangleException)
                        {
                            ok = false;
                            break;
                        }
                    }
                    if (!ok)
                    {
                        continue;
                    }
                    Constant head;
                    try
                    {
                        head = EvalApplyFn(new ApplyFn(Symbols.Symbols.Tuple, tuple), subst);
                    }
                    catch (MangleException)
                    {
                        continue;
                    }
                    if (distinct)
                    {
                        if (!seen.TryGetValue(head.Hash(), out List<Constant>? previous))
                        {
                            previous = [];
                            seen[head.Hash()] = previous;
                        }
                        if (previous.Any(existing => existing.Equals(head)))
                        {
                            continue;
                        }
                        previous.Add(head);
                    }
                    tuples = Constant.ListCons(head, tuples);
                }
                return tuples;
            }
            case "fn:collect_to_map":
            {
                if (reduceFn.Args.Count != 2)
                {
                    throw new MangleException($"collect_to_map requires exactly 2 arguments (key, value), got {reduceFn.Args.Count}");
                }
                var entries = new List<KeyValuePair<Constant, Constant>>();
                var seen = new Dictionary<ulong, List<Constant>>();
                foreach (ConstSubstList subst in rows)
                {
                    Constant keyConstant;
                    Constant valueConstant;
                    try
                    {
                        if (EvalExpr(reduceFn.Args[0], subst) is not Constant key)
                        {
                            continue;
                        }
                        if (EvalExpr(reduceFn.Args[1], subst) is not Constant value)
                        {
                            continue;
                        }
                        keyConstant = key;
                        valueConstant = value;
                    }
                    catch (MangleException)
                    {
                        continue;
                    }

                    ulong keyHash = keyConstant.Hash();
                    if (!seen.TryGetValue(keyHash, out List<Constant>? existingKeys))
                    {
                        existingKeys = [];
                        seen[keyHash] = existingKeys;
                    }
                    if (existingKeys.Any(existing => existing.Equals(keyConstant)))
                    {
                        continue;
                    }
                    existingKeys.Add(keyConstant);
                    entries.Add(new KeyValuePair<Constant, Constant>(keyConstant, valueConstant));
                }
                return Constant.Map(entries);
            }
            case "fn:count":
                return Constant.Number(rows.Count);
            case "fn:count_distinct":
            {
                if (rows.Count == 0)
                {
                    return Constant.Number(0);
                }
                IReadOnlyList<Variable> domain = rows[0].Domain;
                long numDistinct = 0;
                var seen = new Dictionary<ulong, List<ConstSubstList>>();
                foreach (ConstSubstList row in rows)
                {
                    Constant[] newTuple = row.GetRow(domain);
                    ulong rowHash = AstHash.HashConstants(newTuple);
                    if (!seen.TryGetValue(rowHash, out List<ConstSubstList>? slot))
                    {
                        slot = [];
                        seen[rowHash] = slot;
                    }
                    bool shouldAdd = true;
                    foreach (ConstSubstList subst in slot)
                    {
                        Constant[] existing = subst.GetRow(domain);
                        if (!Constant.EqualsConstants(existing, newTuple))
                        {
                            shouldAdd = true;
                            break;
                        }
                        shouldAdd = false;
                    }
                    if (shouldAdd)
                    {
                        slot.Add(row);
                        numDistinct++;
                    }
                }
                return Constant.Number(numDistinct);
            }
            case "fn:avg":
            {
                var v = (Variable)reduceFn.Args[0];
                return EvalAvg(RowsFor(v));
            }
            case "fn:max":
            case "fn:float:max":
            case "fn:duration:max":
            case "fn:time:max":
            case "fn:min":
            case "fn:float:min":
            case "fn:duration:min":
            case "fn:time:min":
            case "fn:sum":
            case "fn:float:sum":
            case "fn:duration:sum":
            {
                var v = (Variable)reduceFn.Args[0];
                return ListReducers[symbol](RowsFor(v));
            }
            default:
                throw new MangleException($"unknown reducer {reduceFn.Function}");
        }
    }

    /// <summary>Returns an atom with apply-expressions evaluated.</summary>
    public static Atom EvalAtom(Atom a, Subst? subst) => new(a.Predicate, EvalExprsBase(a.Args, subst));

    /// <summary>Evaluates a pair of base terms.</summary>
    public static (BaseTerm Left, BaseTerm Right) EvalBaseTermPair(BaseTerm left, BaseTerm right, Subst? subst) =>
        (EvalExpr(left, subst), EvalExpr(right, subst));

    private static Constant EvalToString(Constant val)
    {
        if (val.Type == ConstantType.StringType)
        {
            return val;
        }
        FunctionSym toStringFun = val.Type switch
        {
            ConstantType.NameType => Symbols.Symbols.NameToString,
            ConstantType.NumberType => Symbols.Symbols.NumberToString,
            ConstantType.Float64Type => Symbols.Symbols.Float64ToString,
            _ => throw new MangleException($"cannot convert constant to string constant: no conversion for value {val} defined"),
        };
        Constant res = EvalApplyFn(new ApplyFn(toStringFun, [val]), new ConstSubstMap());
        if (res.Type != ConstantType.StringType)
        {
            throw new MangleException("cannot convert constant to string constant: return value of conversion is not of type string");
        }
        return res;
    }

    private static readonly Dictionary<string, Func<IEnumerable<Constant>, Constant>> ListReducers = new()
    {
        ["fn:max"] = it => ReduceNum(it, Constant.Number(long.MinValue), Math.Max),
        ["fn:min"] = it => ReduceNum(it, Constant.Number(long.MaxValue), Math.Min),
        ["fn:sum"] = it => ReduceNum(it, Constant.Number(0), (a, b) => a + b),
        ["fn:float:max"] = it => ReduceFloat(it, -double.MaxValue, Math.Max),
        ["fn:float:min"] = it => ReduceFloat(it, double.MaxValue, Math.Min),
        ["fn:float:sum"] = it => ReduceFloat(it, 0, (a, b) => a + b),
        ["fn:duration:max"] = it => ReduceNum(it, Constant.Duration(long.MinValue), Math.Max),
        ["fn:duration:min"] = it => ReduceNum(it, Constant.Duration(long.MaxValue), Math.Min),
        ["fn:duration:sum"] = it => ReduceNum(it, Constant.Duration(0), (a, b) => a + b),
        ["fn:time:max"] = it => ReduceNum(it, Constant.Time(long.MinValue), Math.Max),
        ["fn:time:min"] = it => ReduceNum(it, Constant.Time(long.MaxValue), Math.Min),
    };

    private static Constant ReduceNum(IEnumerable<Constant> it, Constant empty, Func<long, long, long> combine)
    {
        using IEnumerator<Constant> enumerator = it.GetEnumerator();
        if (!enumerator.MoveNext())
        {
            return empty;
        }
        Constant acc = enumerator.Current;
        if (acc.Type != empty.Type)
        {
            throw new MangleException($"expected {empty.Type}, got {acc}");
        }
        while (enumerator.MoveNext())
        {
            Constant c = enumerator.Current;
            if (c.Type != empty.Type)
            {
                throw new MangleException($"cannot reduce constants of different types: {acc} and {c}");
            }
            acc = new ConstantValueFactory().WithNumValue(acc, combine(acc.NumValue, c.NumValue));
        }
        return acc;
    }

    private static Constant ReduceFloat(IEnumerable<Constant> it, double init, Func<double, double, double> combine)
    {
        double acc = init;
        foreach (Constant c in it)
        {
            acc = combine(acc, c.Float64Value());
        }
        return Constant.Float64(acc);
    }

    private static Constant EvalAvg(IEnumerable<Constant> it)
    {
        double sum = 0;
        int n = 0;
        foreach (Constant c in it)
        {
            n++;
            if (c.Type == ConstantType.Float64Type)
            {
                sum += c.Float64Value();
            }
            else
            {
                sum += c.NumberValue();
            }
        }
        return Constant.Float64(n == 0 ? double.NaN : sum / n);
    }

    // Helper that rebuilds a constant of the same primitive type with a new value.
    private sealed class ConstantValueFactory
    {
        public Constant WithNumValue(Constant c, long value) => c.Type switch
        {
            ConstantType.NumberType => Constant.Number(value),
            ConstantType.DurationType => Constant.Duration(value),
            ConstantType.TimeType => Constant.Time(value),
            _ => throw new MangleException($"cannot update value of constant {c}"),
        };
    }

    private static void RequireCount(Constant[] args, int count, string what)
    {
        if (args.Length != count)
        {
            throw new MangleException($"expected {count} {what} argument(s), got {args.Length} argument(s)");
        }
    }

    private static void RequireEven(Constant[] args)
    {
        if (args.Length % 2 != 0)
        {
            throw new MangleException($"expected even list argument, got {args.Length} argument(s)");
        }
    }

    private static Constant RequireName(Constant c, string message) =>
        c.Type == ConstantType.NameType ? c : throw new MangleException(message);

    private static long RequireTimeArg(Constant[] args, string what)
    {
        RequireCount(args, 1, "argument");
        try
        {
            return args[0].TimeValue();
        }
        catch (MangleException e)
        {
            throw new MangleException($"{what} argument must be time: {e.Message}", e);
        }
    }

    private static long RequireDurationArg(Constant[] args, string what)
    {
        RequireCount(args, 1, "argument");
        try
        {
            return args[0].DurationValue();
        }
        catch (MangleException e)
        {
            throw new MangleException($"{what} argument must be duration: {e.Message}", e);
        }
    }

    private static string ReplaceFirst(string input, string oldValue, string newValue, int count)
    {
        if (count < 0)
        {
            return input.Replace(oldValue, newValue, StringComparison.Ordinal);
        }
        if (oldValue.Length == 0)
        {
            return input;
        }
        var sb = new StringBuilder();
        int index = 0;
        int replaced = 0;
        while (index < input.Length && replaced < count)
        {
            int found = input.IndexOf(oldValue, index, StringComparison.Ordinal);
            if (found < 0)
            {
                break;
            }
            sb.Append(input, index, found - index).Append(newValue);
            index = found + oldValue.Length;
            replaced++;
        }
        sb.Append(input, index, input.Length - index);
        return sb.ToString();
    }

    private static long FloorMod(long a, long b) => ((a % b) + b) % b;

    private static DateTimeOffset FromNanos(long nanos)
    {
        long ticks = Math.DivRem(nanos, 100, out long rem);
        if (rem < 0)
        {
            ticks -= 1;
        }
        return DateTimeOffset.UnixEpoch.AddTicks(ticks);
    }

    private static long Nanos(DateTimeOffset time) => (time.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100;

    private static TimeZoneInfo LoadZone(string tz, string what)
    {
        try
        {
            return Timezones.ParseTimezone(tz);
        }
        catch (Exception e)
        {
            throw new MangleException($"{what} unknown timezone \"{tz}\": {e.Message}", e);
        }
    }

    private static DateTimeOffset WithZoneOffset(DateTime local, TimeZoneInfo zone)
    {
        TimeSpan offset = zone.GetUtcOffset(DateTime.SpecifyKind(local, DateTimeKind.Unspecified));
        return new DateTimeOffset(local, offset);
    }

    private static long ParseCivil(string s, TimeZoneInfo zone)
    {
        int dot = s.IndexOf('.');
        string main = dot < 0 ? s : s[..dot];
        string frac = dot < 0 ? string.Empty : s[(dot + 1)..];
        DateTime local;
        try
        {
            local = DateTime.ParseExact(main, "yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None);
        }
        catch (FormatException e)
        {
            throw new MangleException($"fn:time:parse_civil failed: {e.Message}", e);
        }
        long extraNanos = 0;
        if (frac.Length > 0)
        {
            if (!frac.All(char.IsAsciiDigit))
            {
                throw new MangleException($"fn:time:parse_civil failed: invalid fraction {frac}");
            }
            string padded = frac.Length >= 9 ? frac[..9] : frac.PadRight(9, '0');
            extraNanos = long.Parse(padded, CultureInfo.InvariantCulture);
        }
        DateTimeOffset withOffset = WithZoneOffset(local, zone);
        return Nanos(withOffset) + extraNanos;
    }

    /// <summary>Formats a time with the same precisions as the Go implementation.</summary>
    public static string FormatWithPrecision(DateTimeOffset tm, string precision, long? nanos = null)
    {
        string date = tm.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        string time = tm.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        string offset = FormatOffset(tm.Offset);
        return precision switch
        {
            "/year" => tm.ToString("yyyy", CultureInfo.InvariantCulture),
            "/month" => tm.ToString("yyyy-MM", CultureInfo.InvariantCulture),
            "/day" => date,
            "/hour" => $"{date}T{tm.ToString("HH", CultureInfo.InvariantCulture)}{offset}",
            "/minute" => $"{date}T{tm.ToString("HH:mm", CultureInfo.InvariantCulture)}{offset}",
            "/second" => $"{date}T{time}{offset}",
            "/millisecond" => $"{date}T{time}.{tm.Millisecond:D3}{offset}",
            "/microsecond" => $"{date}T{time}.{tm.Millisecond:D3}{tm.Ticks % 10_000 / 10:D3}{offset}",
            "/nanosecond" => $"{date}T{FormatNanoFraction(time, tm, nanos)}{offset}",
            _ => throw new MangleException($"unknown precision \"{precision}\""),
        };
    }

    private static string FormatNanoFraction(string time, DateTimeOffset tm, long? nanos)
    {
        long subSecond;
        if (nanos is { } n)
        {
            subSecond = ((n % 1_000_000_000) + 1_000_000_000) % 1_000_000_000;
        }
        else
        {
            subSecond = tm.Ticks % TimeSpan.TicksPerSecond * 100;
        }
        if (subSecond == 0)
        {
            return time;
        }
        string digits = subSecond.ToString("D9", CultureInfo.InvariantCulture).TrimEnd('0');
        return time + "." + digits;
    }

    private static string TrimFraction(string time, DateTimeOffset tm)
    {
        long subSecond = tm.Ticks % TimeSpan.TicksPerSecond;
        if (subSecond == 0)
        {
            return time;
        }
        string digits = subSecond.ToString("D7", CultureInfo.InvariantCulture).TrimEnd('0');
        return time + "." + digits;
    }

    // Go's AddDate normalizes overflow (Jan 31 + 1 month is Mar 2/3) instead of
    // clamping to the end of the target month, as DateTime.AddMonths does.
    private static DateTime AddMonthsNormalized(DateTime local, int months)
    {
        int total = local.Year * 12 + (local.Month - 1) + months;
        int year = Math.DivRem(total, 12, out int rem);
        int month = rem + 1;
        var first = new DateTime(year, month, 1, local.Hour, local.Minute, local.Second, local.Millisecond, DateTimeKind.Unspecified);
        return first.AddDays(local.Day - 1);
    }

    private static DateTime AddYearsNormalized(DateTime local, int years) =>
        AddMonthsNormalized(local, checked(years * 12));

    private static string FormatOffset(TimeSpan offset)
    {
        if (offset == TimeSpan.Zero)
        {
            return "Z";
        }
        string sign = offset < TimeSpan.Zero ? "-" : "+";
        TimeSpan abs = offset.Duration();
        return $"{sign}{abs.Hours:D2}:{abs.Minutes:D2}";
    }
}
